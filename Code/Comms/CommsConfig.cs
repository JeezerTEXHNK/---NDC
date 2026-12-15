namespace MilitaryRP;

/// <summary>
/// Root of config/comms.json: chat distances, drill commands, unit reports, gestures.
/// </summary>
public sealed class CommsConfig
{
	/// <summary>
	/// Who hears ordinary chat, /w (whisper) and /y (yell), in units (about 40 units = 1 m).
	/// </summary>
	public float LocalRadius { get; set; } = 700;
	public float WhisperRadius { get; set; } = 150;
	public float YellRadius { get; set; } = 1600;

	/// <summary>
	/// Drill commands from the radial menu reach everyone this close.
	/// </summary>
	public float CommandRadius { get; set; } = 1500;

	/// <summary>
	/// Lowest rank that may give drill commands (staff always can). Empty = anyone.
	/// </summary>
	public string CommandMinRank { get; set; } = "junior_sergeant";

	public List<string> DrillCommands { get; set; } = new();

	/// <summary>
	/// How long a report marker stays on the unit's screens.
	/// </summary>
	public float MarkerSeconds { get; set; } = 20;

	public List<ReportDefinition> Reports { get; set; } = new();

	/// <summary>
	/// Shown to people nearby as "* 0001 Ник отдаёт воинское приветствие".
	/// </summary>
	public List<string> Gestures { get; set; } = new();

	const string ConfigPath = "config/comms.json";
	static CommsConfig _current;

	public static CommsConfig Current
	{
		get
		{
			if ( _current is null ) Load();
			return _current;
		}
	}

	public static void Load()
	{
		CommsConfig config = null;

		try
		{
			if ( FileSystem.Mounted.FileExists( ConfigPath ) )
				config = FileSystem.Mounted.ReadJson<CommsConfig>( ConfigPath );
		}
		catch ( Exception e )
		{
			Log.Error( $"[MilitaryRP] {ConfigPath} is not valid JSON: {e.Message}" );
		}

		if ( config is null ) Log.Error( $"[MilitaryRP] Could not read {ConfigPath}, using defaults." );

		config ??= new CommsConfig();
		config.DrillCommands ??= new();
		config.Reports ??= new();
		config.Gestures ??= new();
		_current = config;
	}
}

/// <summary>
/// A quick report to the unit, with a marker on everyone's screen.
/// </summary>
public sealed class ReportDefinition
{
	public string Text { get; set; }
	public string Icon { get; set; } = "flag";
	public string Color { get; set; } = "#b7c26a";

	/// <summary>
	/// Marker where the sender is aiming (otherwise where he stands).
	/// </summary>
	public bool AtAim { get; set; }
}
