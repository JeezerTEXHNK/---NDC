namespace MilitaryRP;

/// <summary>
/// Root of config/vehicles.json. Where the seats, colliders and the gun sit is in each vehicle's prefab;
/// everything a server owner may want to balance is here.
/// </summary>
public sealed class VehiclesConfig
{
	/// <summary>
	/// Vehicles on the map at once, all types together.
	/// </summary>
	public int MaxActive { get; set; } = 20;

	/// <summary>
	/// Vehicles one player may have taken from a garage at once.
	/// </summary>
	public int MaxPerPlayer { get; set; } = 1;

	/// <summary>
	/// An empty vehicle nobody used for this long goes back to the garage (0 = never).
	/// </summary>
	public float AbandonMinutes { get; set; } = 15;

	/// <summary>
	/// How long a burnt-out wreck stays.
	/// </summary>
	public float WreckSeconds { get; set; } = 25;

	/// <summary>
	/// Damage for being run over, per unit of speed (1 km/h ≈ 11 units/s). 0 = vehicles don't hurt people.
	/// </summary>
	public float RunOverDamage { get; set; } = 0.25f;

	/// <summary>
	/// Slowest speed that hurts, km/h.
	/// </summary>
	public float RunOverMinSpeed { get; set; } = 25;

	/// <summary>
	/// Loudness of engines, 0..1.
	/// </summary>
	public float EngineVolume { get; set; } = 0.35f;

	public List<VehicleDefinition> Vehicles { get; set; } = new();
}

/// <summary>
/// One type of vehicle.
/// </summary>
public sealed class VehicleDefinition
{
	public string Id { get; set; }
	public string Name { get; set; }
	public string Description { get; set; }

	/// <summary>
	/// Prefab with a <see cref="Vehicle"/>, a Rigidbody, colliders and <see cref="VehicleSeat"/>s.
	/// </summary>
	public string Prefab { get; set; }

	/// <summary>
	/// Who may take it from a garage. Empty = everyone. Services only matter in units that have them.
	/// </summary>
	public List<string> Units { get; set; } = new();
	public List<string> Services { get; set; } = new();
	public string MinRank { get; set; }

	/// <summary>
	/// Ammunition a full set of shells and rockets costs the base (config/supplies.json).
	/// </summary>
	public float AmmoCost { get; set; }

	/// <summary>
	/// A supply truck: how much it carries from the rear depot to the base. 0 = no cargo.
	/// </summary>
	public float Cargo { get; set; }

	/// <summary>
	/// Who may drive it and fire its gun. Empty = everyone. Passenger seats are open to all.
	/// </summary>
	public List<string> CrewUnits { get; set; } = new();
	public List<string> CrewServices { get; set; } = new();

	/// <summary>
	/// Vehicles of this type on the map at once.
	/// </summary>
	public int MaxActive { get; set; } = 5;

	/// <summary>
	/// Seconds before a player may take another one after his was destroyed.
	/// </summary>
	public float Cooldown { get; set; } = 60;

	public float Health { get; set; } = 500;

	/// <summary>
	/// Multiplier on bullet damage: 0 = bulletproof.
	/// </summary>
	public float BulletDamage { get; set; } = 1;

	/// <summary>
	/// Multiplier on damage from grenades, C4, rockets and shells.
	/// </summary>
	public float BlastDamage { get; set; } = 1;

	/// <summary>
	/// Chance that a strong blast (8% of the vehicle's health or more) knocks out the engine, the running gear or the gun.
	/// </summary>
	public float ModuleChance { get; set; } = 0.4f;

	/// <summary>
	/// Turns on the spot, like a tank.
	/// </summary>
	public bool Tracked { get; set; }

	/// <summary>
	/// km/h.
	/// </summary>
	public float MaxSpeed { get; set; } = 80;
	public float MaxReverse { get; set; } = 20;

	/// <summary>
	/// Units per second per second.
	/// </summary>
	public float Acceleration { get; set; } = 220;
	public float Braking { get; set; } = 600;

	/// <summary>
	/// Sideways acceleration the tyres hold before the vehicle slides.
	/// </summary>
	public float Grip { get; set; } = 700;

	/// <summary>
	/// Wheeled: how far the front wheels turn, degrees.
	/// </summary>
	public float SteerAngle { get; set; } = 32;

	/// <summary>
	/// Tracked: degrees per second.
	/// </summary>
	public float TurnRate { get; set; } = 50;

	/// <summary>
	/// Wheel positions along the vehicle, front first, and how far they are from its middle.
	/// </summary>
	public List<float> WheelX { get; set; } = new() { 70, -70 };
	public float WheelY { get; set; } = 35;

	/// <summary>
	/// Litres, and litres burnt per minute at full throttle.
	/// </summary>
	public float Fuel { get; set; } = 60;
	public float FuelPerMinute { get; set; } = 3;

	public float CameraDistance { get; set; } = 280;
	public float CameraHeight { get; set; } = 90;
	public float EnginePitch { get; set; } = 1;

	/// <summary>
	/// Height of the bottom of each axle's wheels in the model, same order as WheelX. Empty = all at 0.
	/// </summary>
	public List<float> WheelZ { get; set; } = new();

	/// <summary>
	/// Damage per unit of speed (above about 35 km/h) when it hits something.
	/// </summary>
	public float CrashDamage { get; set; } = 0.25f;

	/// <summary>
	/// Free space it needs on a garage's spawn place, half the side of a square. 0 = from the wheels.
	/// </summary>
	public float Footprint { get; set; }

	/// <summary>
	/// A helicopter: flies instead of driving. MaxSpeed, MaxReverse, Acceleration and TurnRate apply in the air.
	/// </summary>
	public bool Aircraft { get; set; }

	/// <summary>
	/// Up and down, units per second; the highest it flies, units above the map's zero.
	/// </summary>
	public float ClimbSpeed { get; set; } = 380;
	public float MaxAltitude { get; set; } = 7000;

	/// <summary>
	/// How far it leans at full speed, degrees, and seconds for the rotor to spin up.
	/// </summary>
	public float TiltAngle { get; set; } = 16;
	public float SpoolTime { get; set; } = 6;

	public VehicleGunDefinition Gun { get; set; }

	/// <summary>
	/// Fired by the driver. Shells = rockets carried; ClipSize, ReloadTime and TurnSpeed aren't used.
	/// </summary>
	public VehicleGunDefinition Rockets { get; set; }
	public VehicleSupportDefinition Support { get; set; }
}

/// <summary>
/// The gun of a vehicle, fired from its gunner's seat.
/// </summary>
public sealed class VehicleGunDefinition
{
	public string Name { get; set; } = "Пушка";
	/// <summary>
	/// Prefab of a flying shell. Empty = an automatic cannon that hits at once.
	/// </summary>
	public string Projectile { get; set; }
	public string Sound { get; set; }
	public float Damage { get; set; } = 100;
	public float BlastRadius { get; set; } = 170;
	public float Speed { get; set; } = 6000;

	/// <summary>
	/// Seconds between shots, shots before reloading, seconds to reload, shells carried in total.
	/// </summary>
	public float Delay { get; set; } = 1;
	public int ClipSize { get; set; } = 5;
	public float ReloadTime { get; set; } = 6;
	public int Shells { get; set; } = 30;

	/// <summary>
	/// Degrees per second, and how far up (negative) and down (positive) it aims.
	/// </summary>
	public float TurnSpeed { get; set; } = 60;
	public float MinPitch { get; set; } = -30;
	public float MaxPitch { get; set; } = 8;

	/// <summary>
	/// How far to each side, degrees. 180 = all the way round.
	/// </summary>
	public float MaxYaw { get; set; } = 180;

	/// <summary>
	/// Automatic cannon only: degrees off the aim, and reach.
	/// </summary>
	public float Spread { get; set; } = 0.4f;
	public float Range { get; set; } = 12000;
}

/// <summary>
/// A repair vehicle: standing still with an authorised crew member inside, it services vehicles around it.
/// </summary>
public sealed class VehicleSupportDefinition
{
	public float Radius { get; set; } = 400;

	/// <summary>
	/// Per second.
	/// </summary>
	public float Health { get; set; } = 10;
	public float Fuel { get; set; } = 2;

	/// <summary>
	/// Seconds per shell handed over.
	/// </summary>
	public float ShellSeconds { get; set; } = 6;
}

public static class VehicleCatalog
{
	public const string ConfigPath = "config/vehicles.json";

	/// <summary>
	/// Units per second in one km/h.
	/// </summary>
	public const float KmhToUnits = 10.936f;

	static VehiclesConfig _config;

	public static VehiclesConfig Config
	{
		get
		{
			if ( _config is null ) Load();
			return _config;
		}
	}

	public static void Load()
	{
		VehiclesConfig config = null;

		try
		{
			if ( FileSystem.Mounted.FileExists( ConfigPath ) )
				config = FileSystem.Mounted.ReadJson<VehiclesConfig>( ConfigPath );
		}
		catch ( Exception e )
		{
			Log.Error( $"[MilitaryRP] {ConfigPath} is not valid JSON: {e.Message}" );
		}

		if ( config is null ) Log.Error( $"[MilitaryRP] Could not read {ConfigPath}, no vehicles available." );

		config ??= new VehiclesConfig();
		config.Vehicles ??= new();
		config.Vehicles.RemoveAll( x => string.IsNullOrEmpty( x?.Id ) );

		foreach ( var vehicle in config.Vehicles )
		{
			vehicle.Units ??= new();
			vehicle.Services ??= new();
			vehicle.CrewUnits ??= new();
			vehicle.CrewServices ??= new();
			vehicle.WheelZ ??= new();
			if ( vehicle.WheelX is not { Count: >= 2 } ) vehicle.WheelX = new() { 70, -70 };

			if ( string.IsNullOrEmpty( vehicle.Prefab ) || GameObject.GetPrefab( vehicle.Prefab ) is null )
				Log.Warning( $"[MilitaryRP] Vehicle '{vehicle.Id}': prefab '{vehicle.Prefab}' not found." );

			foreach ( var gun in new[] { vehicle.Gun, vehicle.Rockets } )
			{
				if ( !string.IsNullOrEmpty( gun?.Projectile ) && GameObject.GetPrefab( gun.Projectile ) is null )
					Log.Warning( $"[MilitaryRP] Vehicle '{vehicle.Id}': projectile prefab '{gun.Projectile}' not found." );
			}

			foreach ( var unitId in vehicle.Units.Concat( vehicle.CrewUnits ) )
			{
				if ( UnitCatalog.GetUnit( unitId ) is null )
					Log.Warning( $"[MilitaryRP] Vehicle '{vehicle.Id}': unknown unit '{unitId}'." );
			}
		}

		_config = config;
	}

	public static VehicleDefinition Get( string id )
		=> string.IsNullOrEmpty( id ) ? null : Config.Vehicles.FirstOrDefault( x => x.Id == id );

	/// <summary>
	/// Null when the soldier may take this vehicle from a garage, otherwise the reason.
	/// </summary>
	public static string CheckAccess( Soldier soldier, VehicleDefinition def )
	{
		if ( def is null ) return "Нет такой техники";
		if ( !soldier.IsValid() ) return "Игрок не найден";

		if ( !Matches( soldier, def.Units, def.Services ) )
			return "Техника не положена вашему подразделению или службе";

		if ( !string.IsNullOrEmpty( def.MinRank ) )
		{
			var required = UnitCatalog.GetRankIndex( soldier.Unit, def.MinRank );
			if ( required < 0 || soldier.RankIndex < required ) return "Не хватает звания";
		}

		return null;
	}

	/// <summary>
	/// May the soldier drive it and fire its gun? Administration and event masters always may.
	/// </summary>
	public static bool IsCrew( Soldier soldier, VehicleDefinition def )
	{
		if ( !soldier.IsValid() || def is null ) return false;
		return soldier.IsStaffEventMaster || Matches( soldier, def.CrewUnits, def.CrewServices );
	}

	static bool Matches( Soldier soldier, List<string> units, List<string> services )
	{
		if ( units.Count > 0 && !units.Contains( soldier.UnitId ) ) return false;
		if ( services.Count > 0 && soldier.Unit is { HasServices: true } && !services.Contains( soldier.ServiceId ) ) return false;
		return true;
	}
}
