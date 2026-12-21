namespace MilitaryRP;

/// <summary>
/// A hand grenade in flight or lying on the ground. The host spawns it from the grenade type's prefab
/// (Rigidbody + collider + model), throws it and sets it off when the fuse runs out.
/// </summary>
[Title( "Thrown Grenade" ), Category( "Military RP" ), Icon( "sports_baseball" )]
public sealed class ThrownGrenade : Component
{
	/// <summary>
	/// Id of the type in config/explosives.json.
	/// </summary>
	[Property] public string GrenadeId { get; set; }

	/// <summary>
	/// Host only: number of the soldier who threw it (gets the kills).
	/// </summary>
	public int ThrowerNumber { get; set; }

	TimeSince _sinceThrown;
	bool _done;

	protected override void OnStart()
	{
		_sinceThrown = 0;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || _done ) return;

		var type = ExplosivesCatalog.GetGrenade( GrenadeId );
		if ( type is null )
		{
			_done = true;
			GameObject.Destroy();
			return;
		}

		if ( _sinceThrown < type.Fuse ) return;

		_done = true;
		var position = WorldPosition + Vector3.Up * 4f;

		switch ( type.Effect )
		{
			case ExplosivesCatalog.Smoke:
				Explosives.SmokeScreen( position, type.Radius, type.Duration );
				break;

			case ExplosivesCatalog.Flash:
				Explosives.Flashbang( position, type );
				break;

			default:
				Explosives.Blast( position, type.Radius, type.Damage, type.Force, Soldier.FindByNumber( ThrowerNumber ), type.Name, GameObject );
				break;
		}

		GameObject.Destroy();
	}

	/// <summary>
	/// Host: spawns a grenade of this type flying with <paramref name="velocity"/>.
	/// </summary>
	public static ThrownGrenade Throw( GrenadeType type, Soldier thrower, Vector3 start, Vector3 velocity )
	{
		if ( !Networking.IsHost || type is null ) return null;

		var go = Explosives.ClonePrefab( type.Prefab, new Transform( start, Rotation.LookAt( velocity ) ) );
		if ( !go.IsValid() ) return null;

		var grenade = go.GetOrAddComponent<ThrownGrenade>();
		grenade.GrenadeId = type.Id;
		grenade.ThrowerNumber = thrower?.CharacterNumber ?? 0;

		go.Enabled = true;

		var body = go.GetComponent<Rigidbody>();
		if ( body.IsValid() )
		{
			body.Velocity = velocity;
			body.AngularVelocity = go.WorldRotation.Right * 10f;
		}

		go.NetworkSpawn( true, null );
		return grenade;
	}
}

/// <summary>
/// A rocket from a launcher. The host flies it in a straight line with traces and blows it up on the
/// first thing it touches; clients only see the networked position.
/// </summary>
[Title( "Rocket" ), Category( "Military RP" ), Icon( "rocket_launch" )]
public sealed class Rocket : Component
{
	/// <summary>
	/// Units per second, along the rocket's direction.
	/// </summary>
	[Property] public Vector3 Velocity { get; set; }

	/// <summary>
	/// Seconds before it blows up in the air if it hits nothing.
	/// </summary>
	[Property] public float Lifetime { get; set; } = 6;

	// Host only.
	public int ShooterNumber { get; set; }
	public float Damage { get; set; }
	public float Radius { get; set; }
	public string WeaponName { get; set; }

	/// <summary>
	/// The vehicle that fired it: flies out of it freely.
	/// </summary>
	public GameObject Launcher { get; set; }

	TimeSince _alive;
	bool _done;

	protected override void OnStart()
	{
		_alive = 0;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || _done ) return;

		var shooter = Soldier.FindByNumber( ShooterNumber );
		var start = WorldPosition;
		var end = start + Velocity * Time.Delta;

		var trace = Scene.Trace.Ray( start, end )
			.WithoutTags( "trigger", "playerclip", SoldierHealth.DeadTag )
			.IgnoreGameObjectHierarchy( GameObject )
			.Radius( 2f );

		if ( shooter.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( shooter.GameObject );
		if ( Launcher.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( Launcher );

		var tr = trace.Run();

		if ( tr.Hit || _alive > Lifetime )
		{
			_done = true;
			var at = tr.Hit ? tr.EndPosition - Velocity.Normal * 4f : end;
			Explosives.Blast( at, Radius, Damage, 1.5f, shooter, WeaponName, GameObject );
			GameObject.Destroy();
			return;
		}

		WorldPosition = end;
	}

	/// <summary>
	/// Host: launches a rocket from <paramref name="start"/> along <paramref name="direction"/>.
	/// </summary>
	public static Rocket Launch( WeaponDefinition def, Soldier shooter, Vector3 start, Vector3 direction )
	{
		if ( def is null ) return null;
		return Launch( def.Projectile, shooter, start, direction, def.ProjectileSpeed, def.Damage, def.BlastRadius, def.Name ?? def.Id );
	}

	/// <summary>
	/// Host: the same for a vehicle's gun. <paramref name="launcher"/> is the vehicle.
	/// </summary>
	public static Rocket Launch( string prefab, Soldier shooter, Vector3 start, Vector3 direction, float speed, float damage, float radius, string weaponName, GameObject launcher = null )
	{
		if ( !Networking.IsHost ) return null;

		var go = Explosives.ClonePrefab( prefab, new Transform( start, Rotation.LookAt( direction ) ) );
		if ( !go.IsValid() ) return null;

		var rocket = go.GetOrAddComponent<Rocket>();
		rocket.Velocity = direction.Normal * Math.Max( speed, 100f );
		rocket.ShooterNumber = shooter?.CharacterNumber ?? 0;
		rocket.Damage = damage;
		rocket.Radius = radius;
		rocket.WeaponName = weaponName;
		rocket.Launcher = launcher;

		go.Enabled = true;
		go.NetworkSpawn( true, null );
		return rocket;
	}
}

/// <summary>
/// A smoke screen. The particles run on every client; the host removes the object once they've faded.
/// </summary>
[Title( "Smoke Cloud" ), Category( "Military RP" ), Icon( "cloud" )]
public sealed class SmokeCloud : Component
{
	/// <summary>
	/// How long new smoke keeps coming.
	/// </summary>
	[Property] public float Seconds { get; set; } = 30;

	[Property] public float Radius { get; set; } = 250;

	TimeSince _alive;

	protected override void OnStart()
	{
		_alive = 0;
	}

	protected override void OnFixedUpdate()
	{
		// The last particles live about 10 seconds after the emitters stop.
		if ( Networking.IsHost && _alive > Seconds + 12f )
			GameObject.Destroy();
	}
}

/// <summary>
/// C4 stuck to a surface, or a tripwire across a passage. The host owns it: C4 goes off when its owner
/// presses the detonator, a tripwire when someone walks into the wire. Shooting either, or another blast
/// next to it, sets it off too.
/// </summary>
[Title( "Placed Explosive" ), Category( "Military RP" ), Icon( "warning" )]
public sealed class PlacedExplosive : Component, Component.IDamageable
{
	/// <summary>
	/// "c4" or "tripwire".
	/// </summary>
	[Property] public string Kind { get; set; }

	/// <summary>
	/// Tripwire: the far end of the wire, in world space (the near end is this object).
	/// </summary>
	[Property] public Vector3 WireEnd { get; set; }

	/// <summary>
	/// Number of the soldier who set it up. Synced so his HUD can count his charges.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public int OwnerNumber { get; set; }

	// Host only.
	public string OwnerUnit { get; set; }
	public string WeaponId { get; set; }
	public string WeaponName { get; set; }
	public float Damage { get; set; }
	public float Radius { get; set; }
	public bool IsDetonating { get; private set; }

	public bool IsTripwire => Kind == Equipment.Tripwire;

	TimeSince _placed;
	TimeUntil _blastAt;

	protected override void OnStart()
	{
		_placed = 0;

		if ( IsTripwire && !Application.IsDedicatedServer )
			CreateWire();
	}

	/// <summary>
	/// Every machine draws the wire itself; it never moves.
	/// </summary>
	void CreateWire()
	{
		var go = new GameObject( GameObject, true, "wire" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;

		var line = go.AddComponent<LineRenderer>();
		line.UseVectorPoints = true;
		line.VectorPoints = new List<Vector3> { WorldPosition + Vector3.Up * 6f, WireEnd };
		line.Width = 0.25f;
		line.Color = new Color( 0.55f, 0.55f, 0.5f );
		line.CastShadows = false;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;

		if ( IsDetonating )
		{
			if ( _blastAt ) Explode();
			return;
		}

		var config = ExplosivesCatalog.Config;
		if ( config.PlacedLifetime > 0 && _placed > config.PlacedLifetime )
		{
			GameObject.Destroy();
			return;
		}

		if ( IsTripwire && _placed > config.TripwireArmTime && SomeoneOnWire( config ) )
			Detonate( config.TripwireDelay );
	}

	bool SomeoneOnWire( ExplosivesConfig config )
	{
		var a = WorldPosition + Vector3.Up * 6f;
		var b = WireEnd;

		foreach ( var soldier in Soldier.All )
		{
			if ( soldier.GetComponent<SoldierHealth>() is { IsDead: true } ) continue;
			if ( config.TripwireIgnoresOwnUnit && !string.IsNullOrEmpty( OwnerUnit ) && soldier.UnitId == OwnerUnit ) continue;

			// Feet and shins: anywhere up to 30 units above the ground near the wire.
			var feet = soldier.WorldPosition;
			var closest = ClosestOnSegment( feet, a, b );
			var flat = new Vector3( feet.x - closest.x, feet.y - closest.y, 0 );

			if ( flat.Length < 18f && closest.z > feet.z - 8f && closest.z < feet.z + 30f )
				return true;
		}

		return false;
	}

	static Vector3 ClosestOnSegment( Vector3 point, Vector3 a, Vector3 b )
	{
		var ab = b - a;
		var length = ab.LengthSquared;
		if ( length < 0.001f ) return a;

		var t = Math.Clamp( Vector3.Dot( point - a, ab ) / length, 0f, 1f );
		return a + ab * t;
	}

	/// <summary>
	/// Host: goes off after <paramref name="delay"/> seconds.
	/// </summary>
	public void Detonate( float delay )
	{
		if ( !Networking.IsHost || IsDetonating ) return;

		IsDetonating = true;
		_blastAt = Math.Max( delay, 0.05f );
	}

	void Explode()
	{
		var owner = Soldier.FindByNumber( OwnerNumber );
		Explosives.Blast( WorldPosition + WorldRotation.Up * 6f, Radius, Damage, 1f, owner, WeaponName, GameObject );
		GameObject.Destroy();
	}

	/// <summary>
	/// A bullet or a nearby blast sets it off.
	/// </summary>
	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || damage.Damage <= 0 ) return;
		Detonate( damage.Tags.Has( Explosives.DamageTag ) ? 0.15f : 0.05f );
	}
}
