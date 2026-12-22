namespace MilitaryRP;

/// <summary>
/// Root of config/npc.json: how computer-controlled OPFOR soldiers see, aim and move, and their types.
/// </summary>
public sealed class NpcConfig
{
	/// <summary>
	/// No more living NPC soldiers than this at once, whoever asks for them.
	/// </summary>
	public int MaxAlive { get; set; } = 40;
	public float CorpseSeconds { get; set; } = 25;

	/// <summary>
	/// Share of the usual XP and money for killing an NPC instead of a player.
	/// </summary>
	public float RewardShare { get; set; } = 0.4f;

	public float VisionRange { get; set; } = 3600;
	public float VisionAngle { get; set; } = 130;

	/// <summary>
	/// Shots are heard this far; a soldier who found an enemy tells his comrades within AlertRange.
	/// </summary>
	public float HearingRange { get; set; } = 2600;
	public float AlertRange { get; set; } = 1200;
	public float LoseTargetSeconds { get; set; } = 12;

	public float ReactionMin { get; set; } = 0.5f;
	public float ReactionMax { get; set; } = 1.1f;

	/// <summary>
	/// Aiming error in degrees: at first sight, and after AimSettleSeconds of watching the same target.
	/// </summary>
	public float AimErrorStart { get; set; } = 5.5f;
	public float AimErrorBest { get; set; } = 1.3f;
	public float AimSettleSeconds { get; set; } = 3.5f;

	/// <summary>
	/// Bullets of NPC soldiers do this share of the weapon's damage.
	/// </summary>
	public float DamageShare { get; set; } = 0.55f;

	public int BurstMin { get; set; } = 3;
	public int BurstMax { get; set; } = 6;
	public float RestMin { get; set; } = 0.5f;
	public float RestMax { get; set; } = 1.4f;

	public float WalkSpeed { get; set; } = 100;
	public float RunSpeed { get; set; } = 230;

	/// <summary>
	/// Closer than this they stop advancing and fight from where they are.
	/// </summary>
	public float FightRange { get; set; } = 1700;

	public List<NpcType> Types { get; set; } = new();
}

public sealed class NpcType
{
	public string Id { get; set; }
	public string Name { get; set; }
	public string Unit { get; set; } = "opfor";
	public string Rank { get; set; }
	public float Health { get; set; } = 100;

	/// <summary>
	/// One of these at random; list a weapon twice to make it twice as common.
	/// </summary>
	public List<string> Weapons { get; set; } = new();

	/// <summary>
	/// Rocket launcher used against vehicles, with this many rockets.
	/// </summary>
	public string Launcher { get; set; }
	public int Rockets { get; set; }

	/// <summary>
	/// How often this type comes up in a random group. 0 = only when asked for by id.
	/// </summary>
	public float Weight { get; set; } = 1;

	/// <summary>
	/// Above 1: reacts faster and aims better.
	/// </summary>
	public float Skill { get; set; } = 1;
	public float BurstScale { get; set; } = 1;
}

public static class NpcCatalog
{
	public const string ConfigPath = "config/npc.json";

	static NpcConfig _config;

	public static NpcConfig Config
	{
		get
		{
			if ( _config is null ) Load();
			return _config;
		}
	}

	public static void Load()
	{
		NpcConfig config = null;

		try
		{
			if ( FileSystem.Mounted.FileExists( ConfigPath ) )
				config = FileSystem.Mounted.ReadJson<NpcConfig>( ConfigPath );
		}
		catch ( Exception e )
		{
			Log.Error( $"[MilitaryRP] {ConfigPath} is not valid JSON: {e.Message}" );
		}

		if ( config is null ) Log.Error( $"[MilitaryRP] Could not read {ConfigPath}, using defaults." );

		config ??= new NpcConfig();
		config.Types ??= new();
		config.Types.RemoveAll( x => string.IsNullOrEmpty( x?.Id ) );
		if ( config.Types.Count == 0 )
			config.Types.Add( new NpcType { Id = "rifleman", Name = "Боец", Rank = "fighter", Weapons = new() { "ak47" } } );

		_config = config;
	}

	public static NpcType Get( string id ) => Config.Types.FirstOrDefault( x => x.Id == id );

	public static NpcType Random()
	{
		var total = Config.Types.Sum( x => Math.Max( x.Weight, 0f ) );
		var roll = Game.Random.Float( 0f, total );

		foreach ( var type in Config.Types )
		{
			if ( type.Weight <= 0 ) continue;
			roll -= type.Weight;
			if ( roll <= 0 ) return type;
		}

		return Config.Types[0];
	}
}
