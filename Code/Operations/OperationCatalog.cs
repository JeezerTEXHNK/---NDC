namespace MilitaryRP;

/// <summary>
/// Root of config/operations.json.
/// </summary>
public sealed class OperationConfig
{
	/// <summary>
	/// Time to gather and drive out before the clock of the operation starts.
	/// </summary>
	public float PrepareSeconds { get; set; } = 60;
	public float CooldownSeconds { get; set; } = 180;

	/// <summary>
	/// A random operation starts by itself after this long without one. 0 = never.
	/// </summary>
	public float AutoStartMinutes { get; set; } = 45;
	public int AutoStartMinPlayers { get; set; } = 4;

	/// <summary>
	/// While no officer is on the server, any soldier (not a conscript) may start an operation.
	/// </summary>
	public bool AnyoneWithoutOfficers { get; set; } = true;

	/// <summary>
	/// A participant earns one point a second in the combat zone and this many for a kill.
	/// With MinScore points he gets the whole reward, with fewer a matching part.
	/// </summary>
	public float KillScore { get; set; } = 20;
	public float MinScore { get; set; } = 60;

	/// <summary>
	/// Part of the reward given after a failed operation.
	/// </summary>
	public float LoseShare { get; set; } = 0.3f;

	public List<OperationMode> Modes { get; set; } = new();
}

public sealed class OperationMode
{
	public const string Offensive = "offensive";
	public const string Defense = "defense";
	public const string Elimination = "elimination";

	public string Id { get; set; }

	/// <summary>
	/// The rules: "offensive", "defense" or "elimination". Several modes may share one kind.
	/// </summary>
	public string Kind { get; set; }
	public string Name { get; set; }
	public string Icon { get; set; }
	public string Description { get; set; }

	public float Minutes { get; set; } = 20;

	/// <summary>
	/// How close to the target counts as taking part.
	/// </summary>
	public float ZoneRadius { get; set; } = 2200;

	/// <summary>
	/// Enemies per point or wave: this many for one player, plus EnemiesPerPlayer for every further one.
	/// </summary>
	public int Enemies { get; set; } = 6;
	public float EnemiesPerPlayer { get; set; } = 1.5f;
	public int MaxEnemies { get; set; } = 24;

	/// <summary>
	/// Seconds one soldier needs to take a point; in a defence, the enemy to take the base.
	/// </summary>
	public float CaptureSeconds { get; set; } = 40;

	// Offensive: help that comes while a point is being fought for.
	public float ReinforceSeconds { get; set; } = 75;
	public int ReinforceCount { get; set; } = 3;
	public int Reinforcements { get; set; } = 2;

	// Defence.
	public int Waves { get; set; } = 4;
	public float WaveSeconds { get; set; } = 150;
	public float WaveGrowth { get; set; } = 0.25f;

	/// <summary>
	/// For the whole operation, and for every point taken or wave beaten.
	/// </summary>
	public int Xp { get; set; } = 400;
	public int Money { get; set; } = 600;
	public int StepXp { get; set; }
	public int StepMoney { get; set; }

	/// <summary>
	/// Added to the base's stock after a victory.
	/// </summary>
	public float Fuel { get; set; }
	public float Ammo { get; set; }
}

public static class OperationCatalog
{
	public const string ConfigPath = "config/operations.json";

	static OperationConfig _config;

	public static OperationConfig Config
	{
		get
		{
			if ( _config is null ) Load();
			return _config;
		}
	}

	public static void Load()
	{
		OperationConfig config = null;

		try
		{
			if ( FileSystem.Mounted.FileExists( ConfigPath ) )
				config = FileSystem.Mounted.ReadJson<OperationConfig>( ConfigPath );
		}
		catch ( Exception e )
		{
			Log.Error( $"[MilitaryRP] {ConfigPath} is not valid JSON: {e.Message}" );
		}

		if ( config is null ) Log.Error( $"[MilitaryRP] Could not read {ConfigPath}, no operations." );

		config ??= new OperationConfig();
		config.Modes ??= new();
		config.Modes.RemoveAll( x => string.IsNullOrEmpty( x?.Id )
			|| x.Kind is not (OperationMode.Offensive or OperationMode.Defense or OperationMode.Elimination) );
		_config = config;
	}

	public static OperationMode Get( string id ) => Config.Modes.FirstOrDefault( x => x.Id == id );
}