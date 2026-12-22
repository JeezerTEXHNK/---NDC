namespace MilitaryRP;

/// <summary>
/// Root of config/supplies.json: the base's fuel and ammunition.
/// </summary>
public sealed class SupplyConfig
{
	/// <summary>
	/// Off: garages and armories hand out as much as anyone wants.
	/// </summary>
	public bool Enabled { get; set; } = true;

	public float MaxFuel { get; set; } = 3000;
	public float MaxAmmo { get; set; } = 3000;

	/// <summary>
	/// Stock of a server that has no save yet.
	/// </summary>
	public float StartFuel { get; set; } = 1800;
	public float StartAmmo { get; set; } = 1800;

	/// <summary>
	/// Below this share the HUD shows the stock in red.
	/// </summary>
	public float LowShare { get; set; } = 0.2f;

	/// <summary>
	/// A little arrives by itself until the stock reaches TrickleUpTo of the maximum,
	/// so a base nobody supplies isn't stuck forever.
	/// </summary>
	public float TrickleFuelPerMinute { get; set; } = 8;
	public float TrickleAmmoPerMinute { get; set; } = 8;
	public float TrickleUpTo { get; set; } = 0.3f;

	/// <summary>
	/// A vehicle isn't handed out when there is fuel for less than this share of its tank.
	/// </summary>
	public float MinFuelShare { get; set; } = 0.1f;

	/// <summary>
	/// Ammunition for taking or refilling a weapon, by kind ("firearm" for ordinary ones). Missing = free.
	/// </summary>
	public Dictionary<string, float> WeaponCosts { get; set; } = new();

	public float LoadPerSecond { get; set; } = 40;
	public float UnloadPerSecond { get; set; } = 40;

	/// <summary>
	/// For the driver, per 100 units brought to the base.
	/// </summary>
	public float XpPer100 { get; set; } = 15;
	public float MoneyPer100 { get; set; } = 20;
}

public static class SupplyCatalog
{
	public const string ConfigPath = "config/supplies.json";

	static SupplyConfig _config;

	public static SupplyConfig Config
	{
		get
		{
			if ( _config is null ) Load();
			return _config;
		}
	}

	public static void Load()
	{
		SupplyConfig config = null;

		try
		{
			if ( FileSystem.Mounted.FileExists( ConfigPath ) )
				config = FileSystem.Mounted.ReadJson<SupplyConfig>( ConfigPath );
		}
		catch ( Exception e )
		{
			Log.Error( $"[MilitaryRP] {ConfigPath} is not valid JSON: {e.Message}" );
		}

		if ( config is null ) Log.Error( $"[MilitaryRP] Could not read {ConfigPath}, base supplies are unlimited." );

		config ??= new SupplyConfig { Enabled = false };
		config.WeaponCosts ??= new();
		_config = config;
	}

	public static float WeaponCost( WeaponDefinition def )
		=> def is null ? 0f : Config.WeaponCosts.GetValueOrDefault( string.IsNullOrEmpty( def.Kind ) ? "firearm" : def.Kind );
}