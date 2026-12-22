namespace MilitaryRP;

/// <summary>
/// Put one of these in the startup scene. On the host it:
///  - loads (or creates) the player's record when they join,
///  - spawns their soldier,
///  - saves records periodically and when the player leaves.
/// </summary>
[Title( "Game Manager" ), Category( "Military RP" ), Icon( "hub" )]
public sealed class GameManager : Component, Component.INetworkListener, IChatEvent
{
	public static GameManager Instance { get; private set; }

	/// <summary>
	/// Tag of the player's movement collider. Weapons ignore it and hit the body's hitboxes.
	/// </summary>
	public const string PlayerColliderTag = "playercontroller";

	/// <summary>
	/// Optional player prefab. When empty, a default player (PlayerController + citizen body) is built in code.
	/// </summary>
	[Property] public GameObject PlayerPrefab { get; set; }

	/// <summary>
	/// Seconds between automatic saves of all online players.
	/// </summary>
	[Property] public float AutoSaveInterval { get; set; } = 60f;

	/// <summary>
	/// Start a lobby automatically when the scene is played in the editor.
	/// </summary>
	[Property] public bool StartServerOnPlay { get; set; } = true;

	public IPlayerStore Store { get; private set; }

	TimeSince _sinceAutoSave;
	readonly Dictionary<Guid, TimeSince> _sessionStart = new();

	/// <summary>
	/// Records of players currently online (host only), so they can still be saved
	/// when the scene shuts down and the player objects are already gone.
	/// </summary>
	readonly Dictionary<long, PlayerRecord> _online = new();

	/// <summary>
	/// Soldier spawned for each connection (host only). Looked up by connection id because
	/// on disconnect the connection may already be gone from Connection.All.
	/// </summary>
	readonly Dictionary<Guid, Soldier> _soldiers = new();

	protected override void OnAwake()
	{
		Instance = this;
		GameMenus.CloseAll();
		UnitCatalog.Load();
		WeaponCatalog.Load();
		ProgressionCatalog.Load();
		CommsConfig.Load();
		CharacterCatalog.Load();
		ExplosivesCatalog.Load();
		TasksCatalog.Load();
		VehicleCatalog.Load();
		UniformCatalog.Load();
		NpcCatalog.Load();
		OperationCatalog.Load();
		SupplyCatalog.Load();
	}

	/// <summary>
	/// Chat typed in the engine's chat box (Enter): routed into RP channels on the host.
	/// </summary>
	void IChatEvent.OnChatMessage( ChatMessageEvent e ) => ChatSystem.OnChatMessage( e );

	protected override void OnDestroy()
	{
		// Scene is closing (server shutdown, or Stop in the editor): save everyone.
		if ( Store is not null )
		{
			foreach ( var record in _online.Values )
			{
				record.LastSeenUtc = DateTime.UtcNow;
				Store.Save( record );
			}
		}

		if ( Instance == this ) Instance = null;
	}

	protected override async Task OnLoad()
	{
		if ( Scene.IsEditor ) return;

		if ( StartServerOnPlay && !Networking.IsActive )
		{
			LoadingScreen.Title = "Создание сервера";
			await Task.DelayRealtimeSeconds( 0.1f );
			Networking.CreateLobby( new() );
		}
	}

	protected override void OnStart()
	{
		if ( Networking.IsHost ) EnsureHostInitialized();
	}

	/// <summary>
	/// Host-only setup. Called lazily because a client can become active before OnStart has run.
	/// </summary>
	void EnsureHostInitialized()
	{
		if ( Store is not null ) return;

		Store = new LocalPlayerStore();
		AdminSystem.Load();
		Progression.Reset();
		_sinceAutoSave = 0;
	}

	/// <summary>
	/// Called on the host when someone tries to connect. Banned players are turned away here.
	/// </summary>
	bool INetworkListener.AcceptConnection( Connection channel, ref string reason )
	{
		if ( channel.IsHost ) return true;

		var ban = BanList.Check( channel.SteamId.Value );
		if ( ban is null ) return true;

		Log.Info( $"[MilitaryRP] {channel.DisplayName} ({channel.SteamId}) refused: banned" );
		reason = ban;
		return false;
	}

	/// <summary>
	/// Called on the host when a client has fully loaded and is ready to play.
	/// </summary>
	void INetworkListener.OnActive( Connection channel )
	{
		Log.Info( $"[MilitaryRP] {channel.DisplayName} ({channel.SteamId}) joined" );
		EnsureHostInitialized();

		var record = LoadOrCreateRecord( channel );
		_sessionStart[channel.Id] = 0;
		_online[record.SteamId] = record;

		_soldiers[channel.Id] = SpawnSoldier( channel, record );
	}

	/// <summary>
	/// Called on the host when a client leaves.
	/// </summary>
	void INetworkListener.OnDisconnected( Connection channel )
	{
		_soldiers.Remove( channel.Id, out var soldier );

		if ( soldier.IsValid() && soldier.Record is not null )
		{
			SaveSoldier( soldier, channel );
		}

		_sessionStart.Remove( channel.Id );
		_online.Remove( channel.SteamId.Value );

		if ( soldier.IsValid() )
		{
			// C4 and tripwires of someone who left can't be removed or set off by him any more.
			Explosives.RemoveOwnedBy( soldier.CharacterNumber );
			soldier.GameObject.Destroy();
		}
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || Store is null ) return;

		Progression.Tick();
		DailyTasks.Tick();
		Police.Tick();
		ServerState.Ensure();

		if ( _sinceAutoSave >= AutoSaveInterval )
		{
			_sinceAutoSave = 0;
			SaveAll();
		}
	}

	PlayerRecord LoadOrCreateRecord( Connection channel )
	{
		var steamId = channel.SteamId.Value;
		var record = Store.Load( steamId );

		if ( record is null )
		{
			var unit = UnitCatalog.DefaultUnit;
			record = new PlayerRecord
			{
				SteamId = steamId,
				CharacterNumber = Store.AllocateCharacterNumber(),
				Nick = channel.DisplayName,
				UnitId = unit?.Id,
				RankId = UnitCatalog.GetStartRank( unit )?.Id,
				FirstJoinUtc = DateTime.UtcNow,
			};

			Log.Info( $"[MilitaryRP] New player {record.Nick}, number {record.CharacterNumber:0000}" );
		}

		FixRecord( record );
		record.LastSeenUtc = DateTime.UtcNow;
		Store.Save( record );
		return record;
	}

	/// <summary>
	/// Repairs records that point at units/ranks that were removed or renamed in the config.
	/// </summary>
	static void FixRecord( PlayerRecord record )
	{
		var unit = UnitCatalog.GetUnit( record.UnitId );
		if ( unit is null )
		{
			unit = UnitCatalog.DefaultUnit;
			record.UnitId = unit?.Id;
			record.RankId = null;
			record.ServiceId = null;
		}

		if ( UnitCatalog.GetRank( unit, record.RankId ) is null )
			record.RankId = UnitCatalog.GetStartRank( unit )?.Id;

		if ( unit is not null && unit.HasServices && unit.GetService( record.ServiceId ) is null )
			record.ServiceId = unit.Services[0].Id;

		if ( unit is not null && !unit.HasServices )
			record.ServiceId = null;

		record.GetUnitProgress( record.UnitId );
		record.Awards ??= new();
		record.CharacterLevel = Math.Max( 1, record.CharacterLevel );
	}

	Soldier SpawnSoldier( Connection channel, PlayerRecord record )
	{
		var spawn = PickSpawn( UnitCatalog.GetUnit( record.UnitId )?.IsEvent ?? false );
		var player = PlayerPrefab.IsValid()
			? PlayerPrefab.Clone( spawn, name: $"Soldier - {record.Nick}" )
			: CreateDefaultPlayer( spawn, $"Soldier - {record.Nick}" );

		var soldier = player.GetOrAddComponent<Soldier>();
		player.GetOrAddComponent<BaseInventoryComponent>();
		player.GetOrAddComponent<SoldierHealth>();
		player.GetOrAddComponent<SoldierControls>();
		player.GetOrAddComponent<VehicleControls>();
		player.GetOrAddComponent<Parachute>();
		player.GetOrAddComponent<Uniform>();
		player.GetOrAddComponent<SoldierRadio>();
		player.GetOrAddComponent<SoldierVoice>();
		soldier.ApplyRecord( record );

		player.NetworkSpawn( channel );

		// Needs the owner, which only exists after NetworkSpawn.
		soldier.StaffGroup = AdminSystem.GetGroup( channel ) ?? "";

		// Weapons are network objects of their own, parented to the player: only after the player exists on the network.
		player.GetComponent<SoldierHealth>().Revive();
		Loadout.GiveSpawnLoadout( soldier );

		// Left the server while arrested: straight back into the cell.
		Police.PutInCell( soldier );

		return soldier;
	}

	static GameObject CreateDefaultPlayer( Transform spawn, string name )
	{
		var go = new GameObject( true, name );
		go.WorldTransform = spawn.WithScale( 1 );

		var controller = go.AddComponent<PlayerController>();
		controller.CreateBodyRenderer();

		// Bones as GameObjects: weapons attach to the "hold_r" bone, without it they'd lie at the feet.
		controller.Renderer.CreateBoneObjects = true;

		// Tag the movement capsule so bullets skip it and hit the hitboxes instead.
		controller.BodyCollisionTags = new TagSet();
		controller.BodyCollisionTags.Add( PlayerColliderTag );
		foreach ( var child in go.Children.Where( x => x.Name == "Colliders" ) )
			child.Tags.Add( PlayerColliderTag );

		// Per-bone hitboxes, so bullets can tell a headshot from a leg hit.
		var hitboxes = controller.Renderer.GameObject.AddComponent<ModelHitboxes>();
		hitboxes.Renderer = controller.Renderer;
		hitboxes.Target = go;

		var inventory = go.AddComponent<BaseInventoryComponent>();
		inventory.Behaviour = BaseInventoryComponent.InventoryBehaviour.Hotbar;
		inventory.MaxSlots = WeaponCatalog.MaxSlots;

		return go;
	}

	/// <summary>
	/// The army appears at the base, players of the OPFOR side where their soldiers come from.
	/// </summary>
	Transform PickSpawn( bool opfor = false )
	{
		if ( opfor && OperationPoint.All( OperationPoint.PointKind.EnemySpawn ) is { Count: > 0 } enemy )
		{
			var place = Random.Shared.FromList( enemy );
			var position = Scene.NavMesh.GetRandomPoint( place.WorldPosition, place.Radius ) ?? place.WorldPosition;
			return new Transform( position + Vector3.Up * 4f, place.WorldRotation );
		}

		var points = Scene.GetAllComponents<SpawnPoint>().ToArray();
		if ( points.Length == 0 )
			return WorldTransform;

		return Random.Shared.FromArray( points ).WorldTransform;
	}

	/// <summary>
	/// Host only. Writes the soldier's current state back into his record and saves it.
	/// </summary>
	public void SaveSoldier( Soldier soldier, Connection channel = null )
	{
		if ( !Networking.IsHost || Store is null || soldier?.Record is null ) return;

		var record = soldier.Record;
		record.LastSeenUtc = DateTime.UtcNow;

		channel ??= soldier.OwnerConnection;
		if ( channel is not null && _sessionStart.TryGetValue( channel.Id, out var since ) )
		{
			record.PlaytimeSeconds += since.Relative;
			_sessionStart[channel.Id] = 0;
		}

		Store.Save( record );
		soldier.PlaytimeSeconds = record.PlaytimeSeconds;
	}

	public void SaveAll()
	{
		foreach ( var soldier in Soldier.All.ToArray() )
		{
			SaveSoldier( soldier );
		}
	}

	readonly List<Soldier> _bots = new();
	int _botCounter;

	public IReadOnlyList<Soldier> Bots => _bots;

	/// <summary>
	/// Host only. A test soldier without a player behind it: stands still, can be shot, healed,
	/// cuffed and arrested. Numbers start at 9001; bots are never saved.
	/// </summary>
	public Soldier SpawnBot( string unitId ) => SpawnBot( unitId, null, null );

	/// <summary>
	/// Host only. A computer-controlled soldier: the same body as a bot, with <see cref="NpcSoldier"/> in charge.
	/// Use <see cref="NpcSoldier.Spawn"/>, which also gives him an order.
	/// </summary>
	public Soldier SpawnNpc( NpcType type, Transform place ) => SpawnBot( type?.Unit, type, place );

	Soldier SpawnBot( string unitId, NpcType npc, Transform? place )
	{
		if ( !Networking.IsHost ) return null;

		var unit = UnitCatalog.GetUnit( unitId ) ?? UnitCatalog.GetUnit( "motor501" ) ?? UnitCatalog.DefaultUnit;
		_botCounter++;

		var record = new PlayerRecord
		{
			SteamId = 0, // 0 = the store never saves it
			CharacterNumber = 9000 + _botCounter,
			Nick = npc is null ? $"Бот {_botCounter}" : npc.Name ?? npc.Id,
			UnitId = unit?.Id,
			RankId = npc?.Rank ?? UnitCatalog.GetStartRank( unit )?.Id,
			FirstJoinUtc = DateTime.UtcNow,
		};
		FixRecord( record );

		var spawn = place ?? PickSpawn();
		var name = $"Bot - {record.Nick}";
		var player = PlayerPrefab.IsValid() ? PlayerPrefab.Clone( spawn, name: name ) : CreateDefaultPlayer( spawn, name );

		// The host owns the bot, so its controller must not read the host's keyboard, mouse or camera.
		var controller = player.GetComponent<PlayerController>();
		if ( controller.IsValid() )
		{
			controller.UseInputControls = false;
			controller.UseLookControls = false;
			controller.UseCameraControls = false;
		}

		var soldier = player.GetOrAddComponent<Soldier>();
		soldier.IsBot = true;
		soldier.IsNpc = npc is not null;

		// Nor may its weapons: the inventory would feed them the host's mouse buttons.
		player.GetOrAddComponent<BaseInventoryComponent>().ManualPumping = true;
		player.GetOrAddComponent<SoldierHealth>();
		player.GetOrAddComponent<SoldierControls>();
		player.GetOrAddComponent<VehicleControls>();
		player.GetOrAddComponent<Parachute>();
		player.GetOrAddComponent<Uniform>();
		soldier.ApplyRecord( record );

		if ( npc is not null ) player.GetOrAddComponent<NpcSoldier>();

		player.NetworkSpawn();

		player.GetComponent<SoldierHealth>().Revive();
		if ( npc is null ) Loadout.GiveSpawnLoadout( soldier );
		else player.GetComponent<NpcSoldier>().Setup( npc );

		_bots.Add( soldier );
		return soldier;
	}

	public void RemoveBot( Soldier bot )
	{
		if ( !Networking.IsHost || !bot.IsValid() || !bot.IsBot ) return;

		_bots.Remove( bot );
		bot.GameObject.Destroy();
	}

	public int RemoveAllBots()
	{
		var count = 0;
		foreach ( var bot in _bots.ToArray() )
		{
			if ( bot.IsValid() ) count++;
			RemoveBot( bot );
		}

		_bots.Clear();
		return count;
	}

	/// <summary>
	/// Host only. Brings a soldier (dead or alive) back at a spawn point with full health and his spawn weapons.
	/// </summary>
	public void Respawn( Soldier soldier )
	{
		if ( !Networking.IsHost || !soldier.IsValid() ) return;

		// Arrested soldiers come back in the cell, without weapons.
		if ( soldier.Record is { ArrestSecondsLeft: > 0 } )
		{
			soldier.GetComponent<SoldierHealth>()?.Revive();
			Police.PutInCell( soldier );
			return;
		}

		var spawn = PickSpawn( soldier.IsOpfor );
		soldier.TeleportTo( spawn.Position, spawn.Rotation );

		soldier.GetComponent<SoldierHealth>()?.Revive();
		Loadout.GiveSpawnLoadout( soldier );
	}
}
