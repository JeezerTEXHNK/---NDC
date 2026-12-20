namespace MilitaryRP;

/// <summary>
/// Root of config/explosives.json: grenade types and shared blast settings.
/// The items that carry them (grenade pouch, C4, tripwire, launcher) live in weapons.json.
/// </summary>
public sealed class ExplosivesConfig
{
	public List<GrenadeType> Grenades { get; set; } = new();

	/// <summary>
	/// Speed of a full throw (ЛКМ) and of a short underhand throw (ПКМ), units per second.
	/// </summary>
	public float ThrowSpeed { get; set; } = 850;
	public float ShortThrowSpeed { get; set; } = 380;

	/// <summary>
	/// Seconds between two throws.
	/// </summary>
	public float ThrowDelay { get; set; } = 1.2f;

	/// <summary>
	/// The blast effect (fire, smoke, sound). Its own damage is switched off, the game deals the damage.
	/// </summary>
	public string ExplosionPrefab { get; set; } = "/prefabs/engine/explosion_med.prefab";

	/// <summary>
	/// The smoke screen of a smoke grenade.
	/// </summary>
	public string SmokePrefab { get; set; } = "prefabs/explosives/smoke_cloud.prefab";

	/// <summary>
	/// Sound of a flashbang going off.
	/// </summary>
	public string FlashSound { get; set; } = "sounds/explosives/mrp_flashbang.sound";

	/// <summary>
	/// C4 and tripwires disappear after this many seconds if nobody sets them off (0 = never).
	/// </summary>
	public float PlacedLifetime { get; set; } = 900;

	/// <summary>
	/// A tripwire is harmless for this many seconds after it is set up.
	/// </summary>
	public float TripwireArmTime { get; set; } = 3;

	/// <summary>
	/// Seconds between the wire being touched and the blast.
	/// </summary>
	public float TripwireDelay { get; set; } = 0.6f;

	/// <summary>
	/// Longest tripwire wire, units.
	/// </summary>
	public float TripwireLength { get; set; } = 220;

	/// <summary>
	/// Members of the unit that set the tripwire walk through it safely (they know where it is).
	/// </summary>
	public bool TripwireIgnoresOwnUnit { get; set; } = true;

	/// <summary>
	/// How far from the soldier C4 and tripwires may be set up.
	/// </summary>
	public float PlaceRange { get; set; } = 110;
}

/// <summary>
/// One type of hand grenade.
/// </summary>
public sealed class GrenadeType
{
	public string Id { get; set; }

	/// <summary>
	/// Full name: "Осколочная граната Ф-1".
	/// </summary>
	public string Name { get; set; }

	/// <summary>
	/// Short name for the HUD: "Ф-1".
	/// </summary>
	public string ShortName { get; set; }

	/// <summary>
	/// What it does: "frag" (blast damage), "smoke" (smoke screen), "flash" (blinds whoever sees it).
	/// </summary>
	public string Effect { get; set; } = "frag";

	/// <summary>
	/// Prefab of the grenade in flight: a Rigidbody, a collider and a model.
	/// </summary>
	public string Prefab { get; set; }

	/// <summary>
	/// Seconds from the throw to the blast.
	/// </summary>
	public float Fuse { get; set; } = 3.5f;

	/// <summary>
	/// frag: blast radius; smoke: radius of the cloud; flash: how far it blinds.
	/// </summary>
	public float Radius { get; set; } = 350;

	/// <summary>
	/// frag: damage in the centre, falling to zero at the edge.
	/// </summary>
	public float Damage { get; set; }

	/// <summary>
	/// frag: how hard bodies and props are pushed.
	/// </summary>
	public float Force { get; set; } = 1;

	/// <summary>
	/// smoke: how long the cloud lasts; flash: longest blindness (looking straight at it, close).
	/// </summary>
	public float Duration { get; set; }

	public string Label => string.IsNullOrEmpty( ShortName ) ? Name ?? Id : ShortName;
}

public static class ExplosivesCatalog
{
	public const string ConfigPath = "config/explosives.json";

	public const string Frag = "frag";
	public const string Smoke = "smoke";
	public const string Flash = "flash";

	static ExplosivesConfig _config;

	public static ExplosivesConfig Config
	{
		get
		{
			EnsureLoaded();
			return _config;
		}
	}

	public static void EnsureLoaded()
	{
		if ( _config is null ) Load();
	}

	public static void Load()
	{
		ExplosivesConfig config = null;

		try
		{
			if ( FileSystem.Mounted.FileExists( ConfigPath ) )
				config = FileSystem.Mounted.ReadJson<ExplosivesConfig>( ConfigPath );
		}
		catch ( Exception e )
		{
			Log.Error( $"[MilitaryRP] {ConfigPath} is not valid JSON: {e.Message}" );
		}

		if ( config is null ) Log.Error( $"[MilitaryRP] Could not read {ConfigPath}, no grenade types." );

		config ??= new ExplosivesConfig();
		config.Grenades ??= new();
		config.Grenades.RemoveAll( x => string.IsNullOrEmpty( x?.Id ) );

		foreach ( var grenade in config.Grenades )
		{
			if ( grenade.Effect is not (Frag or Smoke or Flash) )
				Log.Warning( $"[MilitaryRP] Grenade '{grenade.Id}': unknown Effect '{grenade.Effect}' ({Frag}, {Smoke}, {Flash})." );

			if ( string.IsNullOrEmpty( grenade.Prefab ) || GameObject.GetPrefab( grenade.Prefab ) is null )
				Log.Warning( $"[MilitaryRP] Grenade '{grenade.Id}': prefab '{grenade.Prefab}' not found." );
		}

		if ( !string.IsNullOrEmpty( config.SmokePrefab ) && GameObject.GetPrefab( config.SmokePrefab ) is null )
			Log.Warning( $"[MilitaryRP] {ConfigPath}: smoke prefab '{config.SmokePrefab}' not found." );

		_config = config;
	}

	public static GrenadeType GetGrenade( string id )
		=> string.IsNullOrEmpty( id ) ? null : Config.Grenades.FirstOrDefault( x => x.Id == id );
}
