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

	/// <summary>
	/// Voice nearby and the radio.
	/// </summary>
	public RadioSettings Radio { get; set; } = new();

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
		config.Radio ??= new();
		config.Radio.Channels ??= new();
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

public sealed class RadioSettings
{
	/// <summary>
	/// How far an ordinary voice (V) carries, in units.
	/// </summary>
	public float VoiceRadius { get; set; } = 900;

	/// <summary>
	/// Someone on the radio closer than this is heard as a person standing there, farther away in the headset.
	/// </summary>
	public float EarDistance { get; set; } = 250;

	/// <summary>
	/// Loudness of the radio, 0-1. Each player also has his own mrp_radio_volume.
	/// </summary>
	public float Volume { get; set; } = 0.8f;

	/// <summary>
	/// Narrow "headset" sound of radio voices.
	/// </summary>
	public bool Effect { get; set; } = true;

	/// <summary>
	/// In the order the channel key goes through them.
	/// </summary>
	public List<RadioChannel> Channels { get; set; } = new();
}

/// <summary>
/// One radio channel from config/comms.json.
/// </summary>
public sealed class RadioChannel
{
	public string Id { get; set; }
	public string Name { get; set; }
	public string Icon { get; set; } = "radio";

	/// <summary>
	/// MHz, for show. Per-unit channels are 1 MHz apart from unit to unit.
	/// </summary>
	public float Frequency { get; set; }

	/// <summary>
	/// Every unit has its own copy of this channel.
	/// </summary>
	public bool PerUnit { get; set; }

	/// <summary>
	/// Who can switch to this channel and talk on it.
	/// </summary>
	public RadioRule Speak { get; set; }

	/// <summary>
	/// Who hears it all the time, whichever channel he is on. The others only hear it when switched to it.
	/// </summary>
	public RadioRule Listen { get; set; }

	public bool CanSpeak( Soldier soldier ) => Speak?.Allows( soldier, PerUnit ) ?? false;
	public bool AlwaysHears( Soldier soldier ) => Listen?.Allows( soldier, PerUnit ) ?? false;

	/// <summary>
	/// Two soldiers are on the same air when their keys match.
	/// </summary>
	public string KeyFor( Soldier soldier ) => PerUnit ? $"{Id}:{soldier.UnitId}" : Id;

	/// <summary>
	/// "501-й МСБ", "501-й МСБ, 1-й взвод" or "Штаб".
	/// </summary>
	public string TitleFor( Soldier soldier )
	{
		if ( !PerUnit ) return Name;
		var unit = soldier.Unit?.ShortName ?? soldier.Unit?.Name ?? "—";
		return Listen?.Everyone == true ? unit : $"{unit}, {Name}";
	}

	public string FrequencyFor( Soldier soldier )
	{
		var value = Frequency;
		if ( PerUnit )
		{
			var units = UnitCatalog.Units;
			for ( int i = 0; i < units.Count; i++ )
			{
				if ( units[i].Id == soldier.UnitId ) value += i;
			}
		}

		return value.ToString( "0.000", System.Globalization.CultureInfo.InvariantCulture );
	}
}

/// <summary>
/// Any matching line is enough: everyone, an officer, a rank from MinRank up, a unit, a service.
/// OPFOR (event units) only gets on a shared channel when its unit is listed.
/// </summary>
public sealed class RadioRule
{
	public bool Everyone { get; set; }
	public bool Officers { get; set; }
	public string MinRank { get; set; }
	public List<string> Units { get; set; }
	public List<string> Services { get; set; }

	public bool Allows( Soldier soldier, bool perUnit )
	{
		if ( !soldier.IsValid() ) return false;
		if ( Units?.Contains( soldier.UnitId ) == true ) return true;
		if ( soldier.IsOpfor && !perUnit ) return false;

		if ( Everyone ) return true;
		if ( Officers && soldier.IsOfficer ) return true;
		if ( !string.IsNullOrEmpty( soldier.ServiceId ) && Services?.Contains( soldier.ServiceId ) == true ) return true;

		if ( string.IsNullOrEmpty( MinRank ) ) return false;
		var required = UnitCatalog.GetRankIndex( soldier.Unit, MinRank );
		return required >= 0 ? soldier.RankIndex >= required : soldier.IsOfficer;
	}
}
