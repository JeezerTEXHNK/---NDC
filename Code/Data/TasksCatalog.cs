namespace MilitaryRP;

/// <summary>
/// config/tasks.json: daily tasks, streak bonus. Read on every machine (the menu shows task texts),
/// tasks are picked and rewarded only by the host (<see cref="DailyTasks"/>).
/// </summary>
public sealed class TasksConfig
{
	/// <summary>
	/// How many tasks a player gets each day.
	/// </summary>
	public int TasksPerDay { get; set; } = 3;

	/// <summary>
	/// The day changes at midnight of this time zone (3 = Moscow).
	/// </summary>
	public int TimeZoneOffsetHours { get; set; } = 3;

	/// <summary>
	/// Rewards are multiplied by this while the streak is on.
	/// </summary>
	public float StreakMultiplier { get; set; } = 1.5f;

	/// <summary>
	/// The streak is on when all tasks were done this many days in a row, up to yesterday.
	/// </summary>
	public int StreakMinDays { get; set; } = 1;

	/// <summary>
	/// Extra reward for finishing every task of the day.
	/// </summary>
	public int AllDoneXp { get; set; } = 300;
	public int AllDoneMoney { get; set; } = 500;

	/// <summary>
	/// Price of swapping the unfinished tasks for new ones (once a day). 0 = free, -1 = disabled.
	/// </summary>
	public int RerollPrice { get; set; } = 250;

	public List<TaskDefinition> Tasks { get; set; } = new();
}

public sealed class TaskDefinition
{
	public string Id { get; set; }

	/// <summary>
	/// Text with {0} for the amount: "Вылечить {0} ед. здоровья сослуживцам".
	/// </summary>
	public string Text { get; set; }

	/// <summary>
	/// Counter that moves the task, see <see cref="DailyTasks.Types"/>.
	/// </summary>
	public string Type { get; set; }

	public int Amount { get; set; } = 1;
	public int Xp { get; set; }
	public int Money { get; set; }

	/// <summary>
	/// Only for these units (empty = everyone).
	/// </summary>
	public List<string> Units { get; set; } = new();

	/// <summary>
	/// Never for these units.
	/// </summary>
	public List<string> ExcludeUnits { get; set; } = new();

	public int MinLevel { get; set; }

	/// <summary>
	/// Relative chance to be picked (default 1).
	/// </summary>
	public float Weight { get; set; } = 1f;

	public string Describe()
	{
		try
		{
			return string.Format( Text ?? Id ?? "", Amount );
		}
		catch ( FormatException )
		{
			return Text ?? Id ?? "";
		}
	}

	public bool FitsFor( string unitId, int level )
	{
		if ( level < MinLevel ) return false;
		if ( Units is { Count: > 0 } && !Units.Contains( unitId ) ) return false;
		if ( ExcludeUnits is { Count: > 0 } && ExcludeUnits.Contains( unitId ) ) return false;
		return true;
	}
}

public static class TasksCatalog
{
	public const string ConfigPath = "config/tasks.json";

	static TasksConfig _config;

	public static TasksConfig Config
	{
		get
		{
			if ( _config is null ) Load();
			return _config;
		}
	}

	public static void Load()
	{
		TasksConfig config = null;

		try
		{
			if ( FileSystem.Mounted.FileExists( ConfigPath ) )
				config = FileSystem.Mounted.ReadJson<TasksConfig>( ConfigPath );
		}
		catch ( Exception e )
		{
			Log.Error( $"[MilitaryRP] {ConfigPath} is not valid JSON: {e.Message}" );
		}

		if ( config is null ) Log.Error( $"[MilitaryRP] Could not read {ConfigPath}, no daily tasks." );

		config ??= new TasksConfig();
		config.Tasks ??= new();
		config.Tasks.RemoveAll( x => string.IsNullOrWhiteSpace( x?.Id ) );
		config.TasksPerDay = Math.Clamp( config.TasksPerDay, 0, 10 );
		config.StreakMultiplier = Math.Max( 1f, config.StreakMultiplier );
		config.StreakMinDays = Math.Max( 1, config.StreakMinDays );

		var seen = new HashSet<string>();
		foreach ( var task in config.Tasks )
		{
			if ( !seen.Add( task.Id ) )
				Log.Warning( $"[MilitaryRP] Task id '{task.Id}' is used twice in {ConfigPath}." );

			if ( !DailyTasks.Types.ContainsKey( task.Type ?? "" ) )
				Log.Warning( $"[MilitaryRP] Task '{task.Id}': unknown Type '{task.Type}' ({string.Join( ", ", DailyTasks.Types.Keys )})." );

			task.Amount = Math.Max( 1, task.Amount );
			task.Units ??= new();
			task.ExcludeUnits ??= new();

			foreach ( var unit in task.Units.Concat( task.ExcludeUnits ) )
			{
				if ( UnitCatalog.GetUnit( unit ) is null )
					Log.Warning( $"[MilitaryRP] Task '{task.Id}': unknown unit '{unit}'." );
			}
		}

		_config = config;
		Log.Info( $"[MilitaryRP] Loaded {config.Tasks.Count} daily tasks." );
	}

	public static TaskDefinition Get( string id )
		=> string.IsNullOrEmpty( id ) ? null : Config.Tasks.FirstOrDefault( x => x.Id == id );
}
