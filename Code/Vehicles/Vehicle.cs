namespace MilitaryRP;

/// <summary>
/// A vehicle people sit in and drive. The host owns and simulates it from the driver's synced input
/// (<see cref="VehicleControls"/>); everyone else sees its networked position.
///
/// The ride is deliberately simple: every wheel is a ray that holds the body up like a spring, and speed,
/// turning and grip act on the body as a whole. It can't be tipped over by its own steering.
/// Numbers come from config/vehicles.json, seats and colliders from the prefab.
/// </summary>
[Title( "Vehicle" ), Category( "Military RP" ), Icon( "directions_car" )]
public sealed partial class Vehicle : Component, Component.IPressable, Component.IDamageable, Component.ICollisionListener
{
	/// <summary>
	/// Id from config/vehicles.json.
	/// </summary>
	[Property] public string VehicleId { get; set; }

	/// <summary>
	/// The turning part of the gun; its forward is where it shoots. Empty for unarmed vehicles.
	/// </summary>
	[Property] public GameObject Gun { get; set; }
	[Property] public GameObject Muzzle { get; set; }

	[Sync( SyncFlags.FromHost )] public float Health { get; set; }
	[Sync( SyncFlags.FromHost )] public float Fuel { get; set; }
	[Sync( SyncFlags.FromHost )] public bool EngineOn { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( OnWreckedChanged ) )] public bool IsWrecked { get; set; }

	/// <summary>
	/// Knocked-out parts, see <see cref="VehicleModules"/>.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public int Broken { get; set; }

	/// <summary>
	/// Character number of whoever took it from the garage, 0 = nobody.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public int OwnerNumber { get; set; }

	public VehicleDefinition Definition => VehicleCatalog.Get( VehicleId );
	public string Title => Definition?.Name ?? VehicleId;
	public Rigidbody Body => GetComponent<Rigidbody>();

	/// <summary>
	/// Forward speed, units per second, negative in reverse.
	/// </summary>
	public float Speed => Body.IsValid() ? Body.Velocity.Dot( WorldRotation.Forward ) : 0f;
	public int SpeedKmh => (int)MathF.Round( MathF.Abs( Speed ) / VehicleCatalog.KmhToUnits );

	/// <summary>
	/// Every seat: driver, gunner, then passengers. The number keys follow this order.
	/// </summary>
	public IReadOnlyList<VehicleSeat> Seats => _seats ??= GetComponentsInChildren<VehicleSeat>( true )
		.OrderBy( x => x.IsDriver ? 0 : x.IsGunner ? 1 : 2 )
		.ToList();

	List<VehicleSeat> _seats;

	public Soldier Driver => Seats.FirstOrDefault( x => x.IsDriver )?.Occupant;
	public Soldier Gunner => Seats.FirstOrDefault( x => x.IsGunner )?.Occupant;
	public bool IsEmpty => !Seats.Any( x => x.IsOccupied );

	public static IEnumerable<Vehicle> All => Game.ActiveScene?.GetAllComponents<Vehicle>() ?? Enumerable.Empty<Vehicle>();

	/// <summary>
	/// Host only: the side the owner was on when he took it, for the "destroyed vehicles" counter.
	/// </summary>
	public bool OwnerIsOpfor { get; set; }

	TimeSince _sinceUsed;
	TimeSince _sinceWrecked;

	// ---------- host: spawning ----------

	/// <summary>
	/// Host: creates a vehicle with full health, fuel and ammunition.
	/// </summary>
	public static Vehicle Spawn( VehicleDefinition def, Transform transform, Soldier owner )
	{
		if ( !Networking.IsHost || def is null ) return null;

		var go = Explosives.ClonePrefab( def.Prefab, transform );
		if ( !go.IsValid() ) return null;

		go.Name = $"Vehicle - {def.Id}";

		var vehicle = go.GetOrAddComponent<Vehicle>();
		vehicle.VehicleId = def.Id;
		vehicle.OwnerNumber = owner.IsValid() ? owner.CharacterNumber : 0;
		vehicle.OwnerIsOpfor = owner.IsValid() && owner.IsOpfor;
		vehicle.Restore();

		go.Enabled = true;
		go.NetworkSpawn( true, null );
		return vehicle;
	}

	/// <summary>
	/// Host: repairs, refuels and rearms completely.
	/// </summary>
	public void Restore()
	{
		var def = Definition;
		if ( !Networking.IsHost || def is null || IsWrecked ) return;

		Health = def.Health;
		Fuel = def.Fuel;
		Broken = 0;
		RestoreGun();
	}

	/// <summary>
	/// Host: everybody out, then the vehicle is gone.
	/// </summary>
	public void Remove()
	{
		if ( !Networking.IsHost ) return;

		foreach ( var seat in Seats )
		{
			if ( seat.GetOccupant() is { } player ) seat.Eject( player );
		}

		GameObject.Destroy();
	}

	protected override void OnStart()
	{
		_sinceUsed = 0;
		if ( IsWrecked ) OnWreckedChanged( false, true );
	}

	// ---------- getting in ----------

	bool IPressable.CanPress( IPressable.Event e )
	{
		var soldier = e.Source?.GetComponent<Soldier>();
		return !IsWrecked && soldier.IsValid() && !soldier.IsRestrained
			&& soldier.GetComponent<SoldierHealth>() is not { IsDead: true }
			&& !VehicleSeat.Of( soldier ).IsValid();
	}

	/// <summary>
	/// Runs on the pressing player's machine: takes the best free seat he may use. The host checks again.
	/// </summary>
	bool IPressable.Press( IPressable.Event e )
	{
		var player = e.Source as PlayerController;
		if ( !player.IsValid() ) return false;

		var soldier = player.GetComponent<Soldier>();
		string reason = null;

		foreach ( var seat in Seats )
		{
			if ( seat.IsOccupied ) continue;

			var error = seat.CheckEnter( soldier );
			if ( error is null )
			{
				seat.Press( e );
				return true;
			}

			reason ??= error;
		}

		Notify.Local( reason ?? "Свободных мест нет" );
		return true;
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e )
	{
		if ( IsWrecked || VehicleSeat.Of( e.Source?.GetComponent<Soldier>() ).IsValid() ) return null;

		var free = Seats.Count( x => !x.IsOccupied );
		return new IPressable.Tooltip( $"{Title} · свободно мест: {free}", "directions_car", "Сесть" );
	}

	/// <summary>
	/// Someone inside asks to change seats (number keys).
	/// </summary>
	[Rpc.Host]
	public void RequestSeat( int index )
	{
		var soldier = Soldier.FindByConnection( Rpc.Caller );
		var current = VehicleSeat.Of( soldier );
		if ( !current.IsValid() || current.Vehicle != this ) return;
		if ( index < 0 || index >= Seats.Count ) return;

		var seat = Seats[index];
		if ( seat == current ) return;

		if ( seat.IsOccupied )
		{
			Notify.Send( Rpc.Caller, "Место занято" );
			return;
		}

		if ( seat.CheckEnter( soldier ) is { } error )
		{
			Notify.Send( Rpc.Caller, error );
			return;
		}

		seat.Place( soldier.GetComponent<PlayerController>() );
	}

	/// <summary>
	/// The driver asks to put an overturned vehicle back on its wheels.
	/// </summary>
	[Rpc.Host]
	public void RequestFlip()
	{
		var soldier = Soldier.FindByConnection( Rpc.Caller );
		if ( !soldier.IsValid() || soldier != Driver || IsWrecked ) return;
		if ( WorldRotation.Up.z > 0.5f || Body.Velocity.Length > 60f ) return;

		WorldPosition += Vector3.Up * 60f;
		WorldRotation = Rotation.FromYaw( WorldRotation.Yaw() );
		Body.Velocity = Vector3.Zero;
		Body.AngularVelocity = Vector3.Zero;
		Transform.ClearInterpolation();
	}

	// ---------- host: every tick ----------

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || Definition is not { } def ) return;

		if ( IsWrecked )
		{
			EngineOn = false;
			SimulateDrive( def, null );
			if ( _sinceWrecked > VehicleCatalog.Config.WreckSeconds ) GameObject.Destroy();
			return;
		}

		var driver = Driver;
		var controls = driver.IsValid() ? driver.GetComponent<VehicleControls>() : null;

		if ( !IsEmpty ) _sinceUsed = 0;

		var abandon = VehicleCatalog.Config.AbandonMinutes;
		if ( abandon > 0 && _sinceUsed > abandon * 60f )
		{
			Log.Info( $"[MilitaryRP] {Title} никто не пользуется, убираем в гараж" );
			Remove();
			return;
		}

		EngineOn = driver.IsValid() && Fuel > 0;
		BurnFuel( def, controls );
		if ( def.Aircraft ) SimulateFlight( def, controls );
		else SimulateDrive( def, controls );
		RunOver( driver );
		CountDistance( driver );

		if ( def.Gun is not null ) TickGun( def.Gun );
		if ( def.Rockets is not null ) TickRockets( def.Rockets, driver, controls );
		if ( def.Support is not null ) TickSupport( def.Support );
		if ( def.Cargo > 0 ) TickCargo( def, driver );
	}

	void BurnFuel( VehicleDefinition def, VehicleControls controls )
	{
		if ( !EngineOn || !controls.IsValid() ) return;

		var load = Math.Max( MathF.Abs( controls.Drive.x ), def.Tracked ? MathF.Abs( controls.Drive.y ) * 0.5f : 0f );

		// Hanging in the air costs fuel too.
		if ( def.Aircraft ) load = HeightAboveGround > 30f ? Math.Max( load, 0.6f ) : load * 0.3f;

		Fuel = Math.Max( 0f, Fuel - def.FuelPerMinute / 60f * (0.1f + load * 0.9f) * Time.Delta );

		if ( Fuel <= 0 ) Notify.Send( Driver?.OwnerConnection, "Топливо закончилось" );
	}

	float _meters;

	void CountDistance( Soldier driver )
	{
		if ( !driver.IsValid() ) return;

		_meters += Body.Velocity.WithZ( 0 ).Length * Time.Delta * 0.0254f;
		if ( _meters < 50f ) return;

		var whole = (int)_meters;
		_meters -= whole;
		DailyTasks.Count( driver, IsAircraft ? DailyTasks.Fly : DailyTasks.Drive, whole );
	}

	// ---------- running people over (host) ----------

	readonly Dictionary<Soldier, TimeSince> _runOver = new();

	void RunOver( Soldier driver )
	{
		var config = VehicleCatalog.Config;
		if ( config.RunOverDamage <= 0 ) return;

		var velocity = Body.Velocity;
		var speed = velocity.Length;
		var threshold = config.RunOverMinSpeed * VehicleCatalog.KmhToUnits;
		if ( speed < threshold ) return;

		var bounds = Body.GetWorldBounds().Grow( 6f );

		foreach ( var soldier in Soldier.All.ToArray() )
		{
			var chest = soldier.WorldPosition + Vector3.Up * 30f;
			if ( !bounds.Contains( chest ) || VehicleSeat.Of( soldier ).IsValid() ) continue;
			if ( soldier.GetComponent<SoldierHealth>() is not { IsDead: false } health ) continue;

			// Standing in the back or on the roof isn't being run over: he moves along with the vehicle.
			var own = soldier.GetComponent<PlayerController>()?.Velocity ?? Vector3.Zero;
			if ( (velocity - own).Length < threshold ) continue;
			if ( velocity.Dot( chest - WorldPosition ) < 0 ) continue;

			if ( _runOver.TryGetValue( soldier, out var since ) && since < 1f ) continue;
			_runOver[soldier] = 0;

			var info = new DamageInfo
			{
				Damage = (speed - threshold * 0.5f) * config.RunOverDamage,
				Attacker = driver.IsValid() ? driver.GameObject : null,
				Weapon = GameObject,
				Position = chest,
			};
			info.Tags.Add( RunOverTag );
			((IDamageable)health).OnDamage( info );
		}
	}

	public const string RunOverTag = "run_over";
}
