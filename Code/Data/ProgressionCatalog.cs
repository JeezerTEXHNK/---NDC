namespace MilitaryRP;

/// <summary>
/// Loads config/progression.json: XP curve, rewards, salary, awards. Read on every machine
/// (the HUD needs the curve, the player card needs award names); rewards are only given by the host.
/// </summary>
public static class ProgressionCatalog
{
	public const string ConfigPath = "config/progression.json";

	static ProgressionConfig _config;
	static Dictionary<string, AwardDefinition> _awards = new();

	public static ProgressionConfig Config
	{
		get
		{
			if ( _config is null ) Load();
			return _config;
		}
	}

	public static IReadOnlyList<AwardDefinition> Awards => Config.Awards;

	public static void Load()
	{
		ProgressionConfig config = null;

		try
		{
			if ( FileSystem.Mounted.FileExists( ConfigPath ) )
				config = FileSystem.Mounted.ReadJson<ProgressionConfig>( ConfigPath );
		}
		catch ( Exception e )
		{
			Log.Error( $"[MilitaryRP] {ConfigPath} is not valid JSON: {e.Message}" );
		}

		if ( config is null )
		{
			Log.Error( $"[MilitaryRP] Could not read {ConfigPath}, using default progression." );
			config = new ProgressionConfig();
		}

		config.Awards ??= new();
		config.MaxCharacterLevel = Math.Max( 1, config.MaxCharacterLevel );
		config.MaxUnitLevel = Math.Max( 1, config.MaxUnitLevel );
		config.XpBase = Math.Max( 1, config.XpBase );
		config.XpGrowth = Math.Max( 1, config.XpGrowth );

		_config = config;
		_awards = new();

		foreach ( var award in config.Awards )
		{
			if ( string.IsNullOrWhiteSpace( award.Id ) )
			{
				Log.Warning( $"[MilitaryRP] An award in {ConfigPath} has no Id, skipped." );
				continue;
			}

			if ( !_awards.TryAdd( award.Id, award ) )
				Log.Warning( $"[MilitaryRP] Award id '{award.Id}' is used twice in {ConfigPath}." );
		}

		Log.Info( $"[MilitaryRP] Loaded progression: {_awards.Count} awards." );
	}

	public static AwardDefinition GetAward( string id )
	{
		if ( string.IsNullOrEmpty( id ) ) return null;
		_ = Config;
		return _awards.GetValueOrDefault( id );
	}

	/// <summary>
	/// XP needed to go from <paramref name="level"/> to the next one.
	/// </summary>
	public static long XpToNext( int level )
	{
		var c = Config;
		var value = c.XpBase * MathF.Pow( c.XpGrowth, Math.Max( 0, level - 1 ) );
		return Math.Max( 1, (long)MathF.Round( value ) );
	}

	/// <summary>
	/// "1 250 ₽"
	/// </summary>
	public static string FormatMoney( long amount )
	{
		var digits = Math.Abs( amount ).ToString();
		var grouped = "";
		for ( int i = 0; i < digits.Length; i++ )
		{
			if ( i > 0 && (digits.Length - i) % 3 == 0 ) grouped += " ";
			grouped += digits[i];
		}

		return $"{(amount < 0 ? "-" : "")}{grouped} {Config.CurrencySign}";
	}
}
