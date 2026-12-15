namespace MilitaryRP;

/// <summary>
/// Bans, kept in the host's data folder (mrp/bans.json). Host only.
/// A banned player is refused while connecting (<see cref="GameManager"/> asks <see cref="Check"/>).
/// </summary>
public static class BanList
{
	const string BansPath = "mrp/bans.json";

	public sealed class BanEntry
	{
		public long SteamId { get; set; }
		public string Nick { get; set; }
		public string Reason { get; set; }
		public string BannedBy { get; set; }
		public DateTime CreatedUtc { get; set; }

		/// <summary>
		/// Null = permanent.
		/// </summary>
		public DateTime? UntilUtc { get; set; }

		public bool IsActive => UntilUtc is null || UntilUtc > DateTime.UtcNow;

		public string Describe()
		{
			var until = UntilUtc is null ? "навсегда" : $"до {UntilUtc.Value.ToLocalTime():dd.MM.yyyy HH:mm}";
			return $"{SteamId} {Nick} — {until}, причина: {Reason} (выдал {BannedBy})";
		}
	}

	public sealed class BanFile
	{
		public List<BanEntry> Bans { get; set; } = new();
	}

	static BanFile _file;

	static BanFile File
	{
		get
		{
			if ( _file is not null ) return _file;

			try
			{
				_file = FileSystem.Data.ReadJson<BanFile>( BansPath, new BanFile() ) ?? new BanFile();
			}
			catch ( Exception e )
			{
				Log.Error( $"[MilitaryRP] {BansPath} is not valid JSON: {e.Message}" );
				_file = new BanFile();
			}

			_file.Bans ??= new();
			return _file;
		}
	}

	static void Save()
	{
		// Expired bans aren't needed any more.
		File.Bans.RemoveAll( x => !x.IsActive );

		FileSystem.Data.CreateDirectory( "mrp" );
		FileSystem.Data.WriteJson( BansPath, File );
	}

	public static IEnumerable<BanEntry> Active => File.Bans.Where( x => x.IsActive );

	/// <summary>
	/// The active ban for this player, or null.
	/// </summary>
	public static BanEntry Find( long steamId ) => Active.FirstOrDefault( x => x.SteamId == steamId );

	/// <summary>
	/// Null when the player may join, otherwise the text shown to him.
	/// </summary>
	public static string Check( long steamId )
	{
		var ban = Find( steamId );
		if ( ban is null ) return null;

		var until = ban.UntilUtc is null ? "навсегда" : $"до {ban.UntilUtc.Value.ToLocalTime():dd.MM.yyyy HH:mm}";
		return $"Вы забанены {until}. Причина: {ban.Reason}";
	}

	/// <param name="minutes">0 or less = permanent.</param>
	public static BanEntry Add( long steamId, string nick, int minutes, string reason, string bannedBy )
	{
		File.Bans.RemoveAll( x => x.SteamId == steamId );

		var entry = new BanEntry
		{
			SteamId = steamId,
			Nick = nick,
			Reason = string.IsNullOrWhiteSpace( reason ) ? "не указана" : reason.Trim(),
			BannedBy = bannedBy,
			CreatedUtc = DateTime.UtcNow,
			UntilUtc = minutes > 0 ? DateTime.UtcNow.AddMinutes( minutes ) : null,
		};

		File.Bans.Add( entry );
		Save();
		return entry;
	}

	public static bool Remove( long steamId )
	{
		var removed = File.Bans.RemoveAll( x => x.SteamId == steamId ) > 0;
		if ( removed ) Save();
		return removed;
	}
}
