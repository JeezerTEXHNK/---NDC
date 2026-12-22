namespace MilitaryRP;

/// <summary>
/// Grenades, C4, tripwires, the rocket launcher and binoculars.
/// The owning client aims and asks; the host checks, spends and spawns.
/// </summary>
public sealed partial class MilitaryWeapon
{
	// ---------- setup ----------

	/// <summary>
	/// Grenades left of each type, "frag:2,smoke:1". Only the host changes it.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public string GrenadeCounts { get; set; } = "";

	void ConfigureExplosives( WeaponDefinition def )
	{
		// The pouch counts each type itself; binoculars never run out.
		if ( def.Kind is Equipment.Grenades or Equipment.Binoculars )
			UsesAmmo = false;

		if ( def.Kind == Equipment.Grenades )
			GrenadeCounts = FullGrenadeCounts( def );
	}

	static string FullGrenadeCounts( WeaponDefinition def )
		=> string.Join( ",", (def.Grenades ?? new()).Where( x => x.Value > 0 ).Select( x => $"{x.Key}:{x.Value}" ) );

	/// <summary>
	/// Host: back to full (the armory).
	/// </summary>
	public void RefillUses()
	{
		if ( !Networking.IsHost ) return;

		var def = Definition;
		if ( def?.Kind == Equipment.Grenades )
		{
			GrenadeCounts = FullGrenadeCounts( def );
			return;
		}

		if ( UsesAmmo && UsesClips )
			Clip1 = ClipMaxSize;
	}

	// ---------- grenades ----------

	/// <summary>
	/// Grenade types this pouch holds, in config order, with how many are left.
	/// </summary>
	public IEnumerable<(GrenadeType Type, int Count)> GrenadeStock()
	{
		var counts = ParseCounts( GrenadeCounts );
		foreach ( var id in Definition?.Grenades?.Keys ?? Enumerable.Empty<string>() )
		{
			var type = ExplosivesCatalog.GetGrenade( id );
			if ( type is not null ) yield return (type, counts.GetValueOrDefault( id ));
		}
	}

	public int GrenadeCount( string id ) => ParseCounts( GrenadeCounts ).GetValueOrDefault( id ?? "" );

	static Dictionary<string, int> ParseCounts( string text )
	{
		var result = new Dictionary<string, int>();
		if ( string.IsNullOrEmpty( text ) ) return result;

		foreach ( var part in text.Split( ',', StringSplitOptions.RemoveEmptyEntries ) )
		{
			var pair = part.Split( ':' );
			if ( pair.Length == 2 && int.TryParse( pair[1], out var count ) )
				result[pair[0]] = count;
		}

		return result;
	}

	void SetGrenadeCount( string id, int count )
	{
		var counts = ParseCounts( GrenadeCounts );
		counts[id] = Math.Max( 0, count );
		GrenadeCounts = string.Join( ",", counts.Select( x => $"{x.Key}:{x.Value}" ) );
	}

	/// <summary>
	/// Owning client: the type ЛКМ / ПКМ throws. R picks the next one.
	/// </summary>
	public string SelectedGrenade { get; private set; }

	/// <summary>
	/// The selected type, or the first one still in the pouch.
	/// </summary>
	public GrenadeType CurrentGrenade
	{
		get
		{
			var stock = GrenadeStock().ToList();
			var selected = stock.FirstOrDefault( x => x.Type.Id == SelectedGrenade );
			if ( selected.Type is not null && selected.Count > 0 ) return selected.Type;
			if ( selected.Type is not null && !stock.Any( x => x.Count > 0 ) ) return selected.Type;

			var first = stock.FirstOrDefault( x => x.Count > 0 );
			return first.Type ?? stock.FirstOrDefault().Type;
		}
	}

	void NextGrenadeType()
	{
		var stock = GrenadeStock().Where( x => x.Count > 0 ).Select( x => x.Type ).ToList();
		if ( stock.Count == 0 )
		{
			Notify.Local( "Гранаты кончились — пополните в оружейной" );
			return;
		}

		var index = stock.FindIndex( x => x.Id == CurrentGrenade?.Id );
		SelectedGrenade = stock[(index + 1) % stock.Count].Id;
	}

	public override bool HasPrimaryAmmo()
	{
		if ( Kind == Equipment.Grenades && IsHeld )
			return GrenadeCount( CurrentGrenade?.Id ) > 0;

		return base.HasPrimaryAmmo();
	}

	/// <summary>
	/// Owning client: throw the selected grenade. Short throws go lower and softer.
	/// </summary>
	void ThrowGrenade( bool shortThrow )
	{
		var type = CurrentGrenade;
		if ( type is null || GrenadeCount( type.Id ) <= 0 ) return;

		var ray = AimRay;
		var direction = ray.Forward;
		var eye = ray.Position;

		if ( shortThrow )
		{
			direction = (direction + Vector3.Up * 0.3f).Normal;
			eye -= Vector3.Up * 16f;
		}

		var start = eye + direction * 24f;
		var tr = Scene.Trace.Ray( ray.Position, start )
			.IgnoreGameObjectHierarchy( Holder?.GameObject ?? GameObject )
			.WithoutTags( "trigger", "playerclip" )
			.Radius( 3f )
			.Run();
		if ( tr.Hit ) start = tr.EndPosition - direction * 4f;

		RequestThrow( type.Id, start, direction, shortThrow );
	}

	TimeSince _sinceHostThrow = 10;

	[Rpc.Host]
	void RequestThrow( string grenadeId, Vector3 start, Vector3 direction, bool shortThrow )
	{
		if ( Rpc.Caller != Network.Owner ) return;
		if ( Kind != Equipment.Grenades ) return;
		if ( !HostCanAct() ) return;

		var config = ExplosivesCatalog.Config;
		if ( _sinceHostThrow < config.ThrowDelay * 0.7f ) return;

		var type = ExplosivesCatalog.GetGrenade( grenadeId );
		var count = GrenadeCount( grenadeId );
		if ( type is null || count <= 0 ) return;

		var user = HolderSoldier;
		if ( start.Distance( user.WorldPosition + Vector3.Up * 50f ) > 120f ) return;

		_sinceHostThrow = 0;
		SetGrenadeCount( grenadeId, count - 1 );

		var speed = shortThrow ? config.ShortThrowSpeed : config.ThrowSpeed;
		var carried = user.GetComponent<PlayerController>()?.Velocity ?? Vector3.Zero;
		var velocity = carried + direction.Normal * speed + Vector3.Up * (shortThrow ? 60f : 100f);

		ThrownGrenade.Throw( type, user, start, velocity );
		DailyTasks.Count( user, DailyTasks.Throw );
	}

	/// <summary>
	/// Host: is the holder alive, free and the caller's own soldier?
	/// </summary>
	bool HostCanAct()
	{
		var user = HolderSoldier;
		if ( !user.IsValid() ) return false;
		if ( HolderHealth is { IsDead: true } ) return false;
		return !user.IsRestrained;
	}

	// ---------- C4 and tripwires ----------

	/// <summary>
	/// Owning client: plant C4 on the surface under the crosshair, or set a tripwire on the ground there.
	/// </summary>
	void PlaceCharge()
	{
		var range = ExplosivesCatalog.Config.PlaceRange;
		var ray = AimRay;

		var tr = Scene.Trace.Ray( ray, range )
			.IgnoreGameObjectHierarchy( Holder?.GameObject ?? GameObject )
			.WithoutTags( "trigger", "playerclip", GameManager.PlayerColliderTag, SoldierHealth.DeadTag )
			.Run();

		if ( !tr.Hit )
		{
			Notify.Local( Kind == Equipment.Tripwire ? "Наведитесь на землю рядом" : "Наведитесь на стену, пол или технику рядом" );
			return;
		}

		if ( tr.GameObject?.Root?.GetComponent<Soldier>() is not null )
		{
			Notify.Local( "Нельзя ставить на людей" );
			return;
		}

		if ( Kind == Equipment.Tripwire && tr.Normal.z < 0.7f )
		{
			Notify.Local( "Растяжку ставят на землю" );
			return;
		}

		RequestPlace( tr.EndPosition, tr.Normal, ray.Forward );
	}

	[Rpc.Host]
	void RequestPlace( Vector3 position, Vector3 normal, Vector3 facing )
	{
		if ( Rpc.Caller != Network.Owner ) return;
		if ( Kind is not (Equipment.C4 or Equipment.Tripwire) ) return;
		if ( !HostCanAct() ) return;
		if ( UsesAmmo && Clip1 <= 0 ) return;

		var def = Definition;
		var user = HolderSoldier;
		var config = ExplosivesCatalog.Config;

		if ( position.Distance( user.WorldPosition + Vector3.Up * 40f ) > config.PlaceRange + 80f )
		{
			Notify.Send( Rpc.Caller, "Слишком далеко" );
			return;
		}

		var placed = Explosives.PlacedBy( user.CharacterNumber ).Count( x => x.WeaponId == def.Id );
		if ( placed >= Math.Max( def.MaxPlaced, 1 ) )
		{
			Notify.Send( Rpc.Caller, $"Уже установлено {placed} из {def.MaxPlaced}" );
			return;
		}

		normal = normal.LengthSquared > 0.01f ? normal.Normal : Vector3.Up;

		// Lie flat on the surface, turned the way the soldier faces.
		var forward = facing - normal * Vector3.Dot( facing, normal );
		if ( forward.LengthSquared < 0.01f ) forward = Vector3.Cross( normal, Vector3.Right );
		var rotation = Rotation.LookAt( forward.Normal, normal );

		var wireEnd = Vector3.Zero;
		var anchor = position + normal * 1f;

		if ( Kind == Equipment.Tripwire )
		{
			// Across the passage in front of the soldier: half the wire to each side of the point.
			var right = rotation.Right;
			var half = config.TripwireLength * 0.5f;
			var middle = position + Vector3.Up * 6f;

			anchor = WireTrace( middle, middle - right * half ) - Vector3.Up * 6f;
			wireEnd = WireTrace( middle, middle + right * half );
		}

		var go = Explosives.ClonePrefab( def.Projectile, new Transform( anchor, rotation ) );
		if ( !go.IsValid() ) return;

		var charge = go.GetOrAddComponent<PlacedExplosive>();
		charge.Kind = Kind;
		charge.WireEnd = wireEnd;
		charge.OwnerNumber = user.CharacterNumber;
		charge.OwnerUnit = user.UnitId;
		charge.WeaponId = def.Id;
		charge.WeaponName = def.Name ?? def.Id;
		charge.Damage = def.Damage;
		charge.Radius = def.BlastRadius;

		go.Enabled = true;
		go.NetworkSpawn( true, null );
		DailyTasks.Count( user, DailyTasks.Plant );

		if ( UsesAmmo ) Clip1 = Math.Max( 0, Clip1 - 1 );

		Notify.Send( Rpc.Caller, Kind == Equipment.Tripwire
			? "Растяжка установлена, через несколько секунд она сработает на чужих"
			: $"Заряд установлен ({placed + 1} из {def.MaxPlaced}). ПКМ — подорвать" );
	}

	/// <summary>
	/// Host: where the wire stops going from <paramref name="from"/> towards <paramref name="to"/>.
	/// </summary>
	Vector3 WireTrace( Vector3 from, Vector3 to )
	{
		var tr = Scene.Trace.Ray( from, to )
			.WithoutTags( "trigger", "playerclip", GameManager.PlayerColliderTag, SoldierHealth.DeadTag, "player" )
			.Run();

		return tr.Hit ? tr.EndPosition - (to - from).Normal * 2f : to;
	}

	[Rpc.Host]
	void RequestDetonate()
	{
		if ( Rpc.Caller != Network.Owner ) return;
		if ( Kind != Equipment.C4 || !HostCanAct() ) return;

		var def = Definition;
		var charges = Explosives.PlacedBy( HolderSoldier.CharacterNumber ).Where( x => x.WeaponId == def.Id ).ToList();
		if ( charges.Count == 0 )
		{
			Notify.Send( Rpc.Caller, "Нет установленных зарядов" );
			return;
		}

		for ( var i = 0; i < charges.Count; i++ )
			charges[i].Detonate( 0.3f + i * 0.15f );
	}

	[Rpc.Host]
	void RequestRemovePlaced()
	{
		if ( Rpc.Caller != Network.Owner ) return;
		if ( Kind != Equipment.Tripwire || !HostCanAct() ) return;

		var user = HolderSoldier;
		var def = Definition;
		var nearest = Explosives.PlacedBy( user.CharacterNumber )
			.Where( x => x.WeaponId == def.Id )
			.OrderBy( x => x.WorldPosition.Distance( user.WorldPosition ) )
			.FirstOrDefault();

		if ( !nearest.IsValid() || nearest.WorldPosition.Distance( user.WorldPosition ) > 160f )
		{
			Notify.Send( Rpc.Caller, "Рядом нет вашей растяжки" );
			return;
		}

		nearest.GameObject.Destroy();
		if ( UsesAmmo ) Clip1 = Math.Min( ClipMaxSize, Math.Max( Clip1, 0 ) + 1 );
		Notify.Send( Rpc.Caller, "Растяжка снята" );
	}

	/// <summary>
	/// C4 or tripwires the local player has set up with this item (for the HUD).
	/// </summary>
	public int PlacedCount()
	{
		var number = HolderSoldier?.CharacterNumber ?? -1;
		return Scene.GetAllComponents<PlacedExplosive>().Count( x => x.OwnerNumber == number && x.Kind == Kind );
	}

	// ---------- rocket launcher ----------

	/// <summary>
	/// Owning client: the rocket itself is spawned by the host, which also spends it.
	/// </summary>
	void FireRocket()
	{
		if ( !HasPrimaryAmmo() ) return;

		ShootEffects();
		AddRecoil();

		var ray = AimRay;
		RequestRocket( ray.Position + ray.Forward * 30f, ray.Forward );
	}

	TimeSince _sinceHostRocket = 10;

	[Rpc.Host]
	void RequestRocket( Vector3 start, Vector3 direction )
	{
		if ( Rpc.Caller != Network.Owner ) return;
		if ( !IsLauncher || !HostCanAct() ) return;
		if ( IsReloading ) return;
		if ( _sinceHostRocket < PrimaryDelay * 0.7f ) return;
		if ( UsesClips && Clip1 <= 0 ) return;

		var user = HolderSoldier;
		if ( start.Distance( user.WorldPosition + Vector3.Up * 50f ) > 150f ) return;

		_sinceHostRocket = 0;
		if ( UsesClips ) Clip1 = Math.Max( 0, Clip1 - 1 );

		Rocket.Launch( Definition, user, start, direction.Normal );
		DailyTasks.Count( user, DailyTasks.Rocket );
	}

	// ---------- binoculars ----------

	/// <summary>
	/// Owning client: ПКМ is held with binoculars in hand.
	/// </summary>
	public bool IsZoomed { get; private set; }

	protected override void OnControl()
	{
		if ( Kind == Equipment.Grenades && Input.Pressed( "reload" ) )
			NextGrenadeType();

		IsZoomed = Kind == Equipment.Binoculars && Input.Down( "attack2" ) && !GameMenus.AnyOpen;

		UpdateAiming();
		base.OnControl();
	}

	protected override void OnHolstered()
	{
		IsZoomed = false;
		StopAiming();
		base.OnHolstered();
	}

	protected override void ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		AimCamera( ref view );
		if ( !IsZoomed ) return;

		var fov = Definition?.Amount ?? 0;
		view.FieldOfView = fov > 1 ? fov : 15f;

		// Through the eyes, even in third person (a little forward, clear of the head).
		var controller = Owner;
		if ( controller.IsValid() )
			view.Position = controller.EyePosition + view.Rotation.Forward * 8f;
	}

	/// <summary>
	/// Owning client: report what the binoculars look at to the unit, with a marker.
	/// </summary>
	void MarkTarget()
	{
		var reports = CommsConfig.Current.Reports;
		var index = reports.FindIndex( x => x.AtAim );
		if ( index < 0 )
		{
			Notify.Local( "В comms.json нет доклада с меткой (AtAim)" );
			return;
		}

		Comms.RequestReport( index, Comms.AimPoint() );
		Notify.Local( "Цель отмечена для подразделения" );
	}
}
