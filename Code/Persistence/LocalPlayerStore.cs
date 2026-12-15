namespace MilitaryRP;

/// <summary>
/// Stores records as JSON files in the host's data folder (FileSystem.Data):
///   mrp/players/{steamid}.json
///   mrp/meta.json
/// Good for development and a single server. Not suitable for several servers sharing progress.
/// </summary>
public sealed class LocalPlayerStore : IPlayerStore
{
	const string Root = "mrp";
	const string PlayersDir = Root + "/players";
	const string MetaPath = Root + "/meta.json";

	sealed class Meta
	{
		public int NextCharacterNumber { get; set; } = 1;
	}

	Meta _meta;

	public LocalPlayerStore()
	{
		FileSystem.Data.CreateDirectory( PlayersDir );
		_meta = ReadOrDefault( MetaPath, new Meta() );
	}

	static string PathFor( long steamId ) => $"{PlayersDir}/{steamId}.json";

	public PlayerRecord Load( long steamId )
	{
		var path = PathFor( steamId );

		// If the main file is broken (crash mid-write), fall back to the previous save.
		return ReadOrDefault<PlayerRecord>( path, null )
			?? ReadOrDefault<PlayerRecord>( path + ".bak", null );
	}

	public void Save( PlayerRecord record )
	{
		if ( record is null || record.SteamId == 0 ) return;

		var path = PathFor( record.SteamId );

		// Keep the previous good save as a backup before overwriting.
		if ( FileSystem.Data.FileExists( path ) )
			FileSystem.Data.WriteAllText( path + ".bak", FileSystem.Data.ReadAllText( path ) );

		FileSystem.Data.WriteJson( path, record );
	}

	public int AllocateCharacterNumber()
	{
		var number = _meta.NextCharacterNumber;
		_meta.NextCharacterNumber++;
		FileSystem.Data.WriteJson( MetaPath, _meta );
		return number;
	}

	static T ReadOrDefault<T>( string path, T fallback )
	{
		if ( !FileSystem.Data.FileExists( path ) ) return fallback;

		try
		{
			return FileSystem.Data.ReadJson( path, fallback );
		}
		catch ( Exception e )
		{
			Log.Error( $"[MilitaryRP] Could not read {path}: {e.Message}" );
			return fallback;
		}
	}
}
