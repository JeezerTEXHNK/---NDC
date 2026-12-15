namespace MilitaryRP;

/// <summary>
/// Loads and validates config/units.json and answers lookups about units and ranks.
/// Read by both host and clients (the file ships with the game).
/// </summary>
public static class UnitCatalog
{
	public const string ConfigPath = "config/units.json";

	static UnitConfig _config;
	static Dictionary<string, UnitDefinition> _units = new();
	static Dictionary<string, RankLadder> _ladders = new();

	public static IReadOnlyList<UnitDefinition> Units => _config?.Units ?? (IReadOnlyList<UnitDefinition>)Array.Empty<UnitDefinition>();

	public static bool IsLoaded => _config is not null;

	public static void EnsureLoaded()
	{
		if ( IsLoaded ) return;
		Load();
	}

	public static void Load()
	{
		UnitConfig config = null;

		try
		{
			if ( FileSystem.Mounted.FileExists( ConfigPath ) )
				config = FileSystem.Mounted.ReadJson<UnitConfig>( ConfigPath );
		}
		catch ( Exception e )
		{
			// Usually a typo in the hand-edited JSON: show where it is.
			Log.Error( $"[MilitaryRP] {ConfigPath} is not valid JSON: {e.Message}" );
		}

		if ( config is null )
		{
			Log.Error( $"[MilitaryRP] Could not read {ConfigPath}, using an empty unit list." );
			config = new UnitConfig();
		}

		_config = config;
		_units = config.Units.Where( x => !string.IsNullOrWhiteSpace( x.Id ) ).ToDictionary( x => x.Id );
		_ladders = config.RankLadders.Where( x => !string.IsNullOrWhiteSpace( x.Id ) ).ToDictionary( x => x.Id );

		Validate();

		Log.Info( $"[MilitaryRP] Loaded {_units.Count} units, {_ladders.Count} rank ladders." );
	}

	static void Validate()
	{
		if ( !_units.Values.Any( x => x.IsDefault ) )
			Log.Warning( "[MilitaryRP] No unit is marked IsDefault, new players will have no unit." );

		foreach ( var unit in _units.Values )
		{
			var ladder = GetLadder( unit );
			if ( ladder is null )
			{
				Log.Warning( $"[MilitaryRP] Unit '{unit.Id}' uses unknown rank ladder '{unit.RankLadder}'." );
				continue;
			}

			if ( !string.IsNullOrEmpty( unit.StartRank ) && GetRankIndex( unit, unit.StartRank ) < 0 )
				Log.Warning( $"[MilitaryRP] Unit '{unit.Id}' has unknown start rank '{unit.StartRank}'." );
		}
	}

	public static UnitDefinition GetUnit( string id )
	{
		if ( string.IsNullOrEmpty( id ) ) return null;
		EnsureLoaded();
		return _units.GetValueOrDefault( id );
	}

	public static UnitDefinition DefaultUnit
	{
		get
		{
			EnsureLoaded();
			return _units.Values.FirstOrDefault( x => x.IsDefault );
		}
	}

	public static RankLadder GetLadder( UnitDefinition unit )
	{
		if ( unit is null ) return null;
		EnsureLoaded();
		return _ladders.GetValueOrDefault( unit.RankLadder ?? "" );
	}

	public static RankDefinition GetRank( UnitDefinition unit, string rankId )
	{
		var ladder = GetLadder( unit );
		return ladder?.Ranks.FirstOrDefault( x => x.Id == rankId );
	}

	/// <summary>
	/// Position of the rank on the unit's ladder, -1 if the rank is not on it.
	/// </summary>
	public static int GetRankIndex( UnitDefinition unit, string rankId )
	{
		var ladder = GetLadder( unit );
		if ( ladder is null ) return -1;
		return ladder.Ranks.FindIndex( x => x.Id == rankId );
	}

	/// <summary>
	/// The rank a soldier gets when joining the unit: StartRank, or the lowest rank on the ladder.
	/// </summary>
	public static RankDefinition GetStartRank( UnitDefinition unit )
	{
		var ladder = GetLadder( unit );
		if ( ladder is null || ladder.Ranks.Count == 0 ) return null;
		return GetRank( unit, unit.StartRank ) ?? ladder.Ranks[0];
	}
}
