namespace MilitaryRP;

/// <summary>
/// The base's stock of fuel and ammunition. One object on the host, seen by everyone, saved in mrp/base.json.
/// Garages and armories take from it; supply trucks and won operations add to it.
/// </summary>
[Title( "Base Supplies" ), Category( "Military RP" ), Icon( "inventory" )]
public sealed class BaseSupplies : Component
{
	public const string SavePath = "mrp/base.json";

	public sealed class SaveData
	{
		public float Fuel { get; set; }
		public float Ammo { get; set; }
	}

	static BaseSupplies _instance;
	public static BaseSupplies Instance => _instance.IsValid() ? _instance : null;

	[Sync( SyncFlags.FromHost )] public float Fuel { get; private set; }
	[Sync( SyncFlags.FromHost )] public float Ammo { get; private set; }

	static SupplyConfig Config => SupplyCatalog.Config;
	public static bool InUse => Config.Enabled && Instance is not null;

	public int FuelShown => (int)MathF.Round( Fuel );
	public int AmmoShown => (int)MathF.Round( Ammo );
	public bool FuelLow => Fuel < Config.MaxFuel * Config.LowShare;
	public bool AmmoLow => Ammo < Config.MaxAmmo * Config.LowShare;

	TimeSince _sinceTrickle;
	TimeSince _sinceSave;
	bool _changed;

	protected override void OnEnabled() => _instance = this;

	protected override void OnDisabled()
	{
		Save();
		if ( _instance == this ) _instance = null;
	}

	/// <summary>
	/// Host: called before the object goes on the network.
	/// </summary>
	public void LoadSave()
	{
		SaveData data = null;

		try
		{
			if ( FileSystem.Data.FileExists( SavePath ) ) data = FileSystem.Data.ReadJson<SaveData>( SavePath );
		}
		catch ( Exception e )
		{
			Log.Error( $"[MilitaryRP] {SavePath} is damaged, starting with a fresh stock: {e.Message}" );
		}

		Fuel = Math.Clamp( data?.Fuel ?? Config.StartFuel, 0f, Config.MaxFuel );
		Ammo = Math.Clamp( data?.Ammo ?? Config.StartAmmo, 0f, Config.MaxAmmo );
	}

	void Save()
	{
		if ( !Networking.IsHost || !_changed ) return;

		_changed = false;
		_sinceSave = 0;
		FileSystem.Data.CreateDirectory( "mrp" );
		FileSystem.Data.WriteJson( SavePath, new SaveData { Fuel = Fuel, Ammo = Ammo } );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !Config.Enabled ) return;

		if ( _sinceTrickle > 10f )
		{
			_sinceTrickle = 0;
			Trickle();
		}

		if ( _sinceSave > 30f ) Save();
	}

	void Trickle()
	{
		var fuelLimit = Config.MaxFuel * Config.TrickleUpTo;
		var ammoLimit = Config.MaxAmmo * Config.TrickleUpTo;

		if ( Fuel < fuelLimit ) Change( Math.Min( Config.TrickleFuelPerMinute / 6f, fuelLimit - Fuel ), 0f );
		if ( Ammo < ammoLimit ) Change( 0f, Math.Min( Config.TrickleAmmoPerMinute / 6f, ammoLimit - Ammo ) );
	}

	void Change( float fuel, float ammo )
	{
		Fuel = Math.Clamp( Fuel + fuel, 0f, Config.MaxFuel );
		Ammo = Math.Clamp( Ammo + ammo, 0f, Config.MaxAmmo );
		_changed = true;
	}

	// ---------- host: for the rest of the game ----------

	/// <summary>
	/// Takes up to this much fuel and returns how much there was. Without a stock everything is granted.
	/// </summary>
	public static float TakeFuel( float amount )
	{
		if ( !InUse ) return Math.Max( amount, 0f );

		var taken = Math.Clamp( amount, 0f, Instance.Fuel );
		if ( taken > 0 ) Instance.Change( -taken, 0f );
		return taken;
	}

	public static float TakeAmmo( float amount )
	{
		if ( !InUse ) return Math.Max( amount, 0f );

		var taken = Math.Clamp( amount, 0f, Instance.Ammo );
		if ( taken > 0 ) Instance.Change( 0f, -taken );
		return taken;
	}

	public static bool HasAmmo( float amount ) => !InUse || Instance.Ammo >= amount;

	public static void Add( float fuel, float ammo )
	{
		if ( InUse && Networking.IsHost ) Instance.Change( Math.Max( fuel, 0f ), Math.Max( ammo, 0f ) );
	}

	/// <summary>
	/// A truck unloads: whatever the base has less of is filled first. Returns how much fitted in.
	/// </summary>
	public static float Deliver( float amount )
	{
		if ( !InUse || amount <= 0 ) return 0f;

		var stock = Instance;
		var fuelRoom = Config.MaxFuel - stock.Fuel;
		var ammoRoom = Config.MaxAmmo - stock.Ammo;
		var fuelFirst = stock.Fuel / Math.Max( Config.MaxFuel, 1f ) <= stock.Ammo / Math.Max( Config.MaxAmmo, 1f );

		var first = Math.Min( amount, fuelFirst ? fuelRoom : ammoRoom );
		var second = Math.Min( amount - first, fuelFirst ? ammoRoom : fuelRoom );
		stock.Change( fuelFirst ? first : second, fuelFirst ? second : first );
		return first + second;
	}
}