namespace MilitaryRP;

/// <summary>
/// Blasts, smoke screens and flashbangs. Damage and decisions happen on the host; the host then tells
/// clients what to show (the blast effect is a networked object, flashes and bangs are RPCs).
/// </summary>
public static class Explosives
{
	/// <summary>
	/// Tag on blast damage: <see cref="SoldierHealth"/> treats it as a hit on the body, not on one limb.
	/// </summary>
	public const string DamageTag = "explosion";

	static ExplosivesConfig Config => ExplosivesCatalog.Config;

	// ---------- blast (host) ----------

	/// <summary>
	/// Host: a blast at <paramref name="position"/>. Damage falls from <paramref name="damage"/> in the
	/// centre to zero at <paramref name="radius"/>, walls shield from it. <paramref name="weaponName"/>
	/// goes on the victim's death screen.
	/// </summary>
	public static void Blast( Vector3 position, float radius, float damage, float force, Soldier attacker, string weaponName, GameObject ignore = null )
	{
		if ( !Networking.IsHost ) return;

		var effect = SpawnBlastEffect( position, weaponName );

		if ( damage <= 0 || radius <= 0 ) return;

		var info = new DamageInfo
		{
			Damage = damage,
			Attacker = attacker.IsValid() ? attacker.GameObject : null,
			Weapon = effect,
		};
		info.Tags.Add( DamageTag );

		RadiusDamage.ApplyDamage( new Sphere( position, radius ), info, force, ignore, occlusion: true );
	}

	/// <summary>
	/// The engine's explosion prefab, networked to everyone, with its own damage switched off:
	/// the game deals the damage itself so body armor, perks and friendly fire apply.
	/// </summary>
	static GameObject SpawnBlastEffect( Vector3 position, string weaponName )
	{
		var path = Config.ExplosionPrefab;
		var prefab = string.IsNullOrEmpty( path ) ? null : ResourceLibrary.Get<PrefabFile>( path );
		if ( prefab is null )
		{
			Log.Warning( $"[MilitaryRP] Explosion prefab '{path}' not found, blast has no effect." );
			return null;
		}

		var go = GameObject.Clone( prefab, new CloneConfig { Transform = new Transform( position ), StartEnabled = false } );
		if ( !go.IsValid() ) return null;

		foreach ( var radiusDamage in go.GetComponentsInChildren<RadiusDamage>( true ) )
		{
			radiusDamage.DamageAmount = 0;
			radiusDamage.PhysicsForceScale = 0;
			radiusDamage.Enabled = false;
		}

		go.AddComponent<BlastSource>().WeaponName = weaponName;
		go.Enabled = true;
		go.NetworkSpawn( true, null );
		return go;
	}

	// ---------- smoke (host) ----------

	/// <summary>
	/// Host: a smoke screen that lasts <paramref name="seconds"/>.
	/// </summary>
	public static void SmokeScreen( Vector3 position, float radius, float seconds )
	{
		if ( !Networking.IsHost ) return;

		var prefab = Config.SmokePrefab;
		if ( string.IsNullOrEmpty( prefab ) || GameObject.GetPrefab( prefab ) is null )
		{
			Log.Warning( $"[MilitaryRP] Smoke prefab '{prefab}' not found." );
			return;
		}

		var go = GameObject.Clone( prefab, new CloneConfig { Transform = new Transform( position ), StartEnabled = false } );
		if ( !go.IsValid() ) return;

		var cloud = go.GetOrAddComponent<SmokeCloud>();
		cloud.Seconds = Math.Max( seconds, 1f );
		cloud.Radius = radius;

		// The emitters stop after the smoke's duration; the particles then fade out on their own.
		foreach ( var emitter in go.GetComponentsInChildren<ParticleEmitter>( true ) )
		{
			emitter.Loop = false;
			emitter.Duration = cloud.Seconds;
		}

		go.Enabled = true;
		go.NetworkSpawn( true, null );
	}

	// ---------- flashbang (host) ----------

	/// <summary>
	/// Host: blinds every player who can see the grenade. Looking at it, close: the full
	/// <see cref="GrenadeType.Duration"/>; facing away or far: much less.
	/// </summary>
	public static void Flashbang( Vector3 position, GrenadeType type )
	{
		if ( !Networking.IsHost ) return;

		ReceiveSound( "flash", position );

		foreach ( var soldier in Soldier.All.ToArray() )
		{
			if ( soldier.IsBot ) continue;

			var connection = soldier.OwnerConnection;
			if ( connection is null ) continue;
			if ( soldier.GetComponent<SoldierHealth>() is { IsDead: true } ) continue;

			var controller = soldier.GetComponent<PlayerController>();
			var eye = soldier.WorldPosition + Vector3.Up * 64f;
			var distance = eye.Distance( position );
			if ( distance > type.Radius ) continue;

			// Walls stop the flash; people and the grenade itself don't.
			var tr = Game.ActiveScene.Trace.Ray( position + Vector3.Up * 4f, eye )
				.WithoutTags( "trigger", "playerclip", "player", "debris", GameManager.PlayerColliderTag, SoldierHealth.DeadTag )
				.Run();
			if ( tr.Hit && tr.GameObject?.Root != soldier.GameObject.Root ) continue;

			var near = 1f - Math.Clamp( distance / type.Radius, 0f, 1f );

			// 1 when looking straight at it, 0.25 with it behind you.
			var facing = 1f;
			if ( controller.IsValid() )
			{
				var dot = Vector3.Dot( controller.EyeAngles.Forward, (position - eye).Normal );
				facing = 0.25f + 0.75f * Math.Clamp( (dot + 0.2f) / 1.2f, 0f, 1f );
			}

			var seconds = type.Duration * MathF.Sqrt( near ) * facing;
			if ( seconds < 0.3f ) continue;

			using ( Rpc.FilterInclude( connection ) )
			{
				ReceiveFlash( seconds );
			}
		}
	}

	/// <summary>
	/// Client: the local player is blinded. The HUD draws white on top of everything while it lasts.
	/// </summary>
	public static float FlashSeconds { get; private set; }
	public static RealTimeUntil FlashLeft { get; private set; }

	/// <summary>
	/// 0..1, how white the local player's screen is right now.
	/// </summary>
	public static float FlashAmount
	{
		get
		{
			if ( FlashSeconds <= 0 ) return 0f;
			var left = (float)FlashLeft.Relative;
			if ( left <= 0 ) return 0f;

			// Fully white for most of it, then fading over the last 1.5 seconds.
			return Math.Clamp( left / Math.Min( 1.5f, FlashSeconds ), 0f, 1f );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ReceiveFlash( float seconds )
	{
		// A second flash doesn't shorten the first one.
		if ( FlashAmount > 0 && (float)FlashLeft.Relative > seconds ) return;

		FlashSeconds = seconds;
		FlashLeft = seconds;
	}

	// ---------- bangs and flashes everyone sees (clients) ----------

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ReceiveSound( string kind, Vector3 position )
	{
		if ( Application.IsDedicatedServer ) return;

		if ( kind == "flash" )
		{
			if ( !string.IsNullOrEmpty( Config.FlashSound ) )
				Sound.Play( Config.FlashSound, position );

			// A short white light, visible around corners too.
			var go = new GameObject( true, "flashbang light" );
			go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			go.WorldPosition = position + Vector3.Up * 8f;

			var light = go.AddComponent<PointLight>();
			light.LightColor = new Color( 6f, 6f, 6f );
			light.Radius = 700f;

			go.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 0.15f;
		}
	}

	// ---------- placed charges (host) ----------

	/// <summary>
	/// C4 and tripwires set up by this soldier.
	/// </summary>
	public static IEnumerable<PlacedExplosive> PlacedBy( int characterNumber )
		=> Game.ActiveScene?.GetAllComponents<PlacedExplosive>().Where( x => x.OwnerNumber == characterNumber && !x.IsDetonating )
			?? Enumerable.Empty<PlacedExplosive>();

	/// <summary>
	/// Host: quietly removes everything this soldier has set up (he left the server).
	/// </summary>
	public static void RemoveOwnedBy( int characterNumber )
	{
		if ( !Networking.IsHost ) return;

		foreach ( var placed in PlacedBy( characterNumber ).ToArray() )
			placed.GameObject.Destroy();
	}

	/// <summary>
	/// Host: removes every placed charge, flying grenade and rocket. Returns how many were removed.
	/// </summary>
	public static int ClearAll()
	{
		if ( !Networking.IsHost ) return 0;

		var scene = Game.ActiveScene;
		if ( !scene.IsValid() ) return 0;

		var objects = scene.GetAllComponents<PlacedExplosive>().Select( x => x.GameObject )
			.Concat( scene.GetAllComponents<ThrownGrenade>().Select( x => x.GameObject ) )
			.Concat( scene.GetAllComponents<Rocket>().Select( x => x.GameObject ) )
			.Concat( scene.GetAllComponents<SmokeCloud>().Select( x => x.GameObject ) )
			.Distinct()
			.ToArray();

		foreach ( var go in objects )
			go.Destroy();

		return objects.Length;
	}

	/// <summary>
	/// Clones a prefab for a networked explosive object, without starting it yet.
	/// </summary>
	public static GameObject ClonePrefab( string path, Transform transform )
	{
		if ( string.IsNullOrEmpty( path ) || GameObject.GetPrefab( path ) is null )
		{
			Log.Warning( $"[MilitaryRP] Explosive prefab '{path}' not found." );
			return null;
		}

		return GameObject.Clone( path, new CloneConfig { Transform = transform, StartEnabled = false } );
	}
}

/// <summary>
/// Sits on a blast effect: what caused it, for the death screen ("Убит: … (Ф-1, взрыв)").
/// </summary>
[Title( "Blast Source" ), Category( "Military RP" ), Icon( "local_fire_department" )]
public sealed class BlastSource : Component
{
	[Property] public string WeaponName { get; set; }
}
