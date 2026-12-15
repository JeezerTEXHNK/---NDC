namespace MilitaryRP;

/// <summary>
/// Staff groups and permission checks. Host only.
///
/// The list lives in the host's data folder (mrp/admins.json), NOT in the game files,
/// so it is never shipped to players. A template file is created on first start.
/// The host of a listen server (whoever pressed Play) is always superadmin.
/// </summary>
public static class AdminSystem
{
	const string AdminsPath = "mrp/admins.json";

	public sealed class AdminEntry
	{
		public long SteamId { get; set; }
		public string Group { get; set; }
		public string Comment { get; set; }
	}

	public sealed class AdminFile
	{
		public List<AdminEntry> Admins { get; set; } = new();
	}

	public static class Groups
	{
		public const string SuperAdmin = "superadmin";
		public const string Admin = "admin";
		public const string EventMaster = "eventmaster";
	}

	static Dictionary<long, string> _groups = new();

	public static void Load()
	{
		_groups.Clear();

		if ( !FileSystem.Data.FileExists( AdminsPath ) )
		{
			FileSystem.Data.CreateDirectory( "mrp" );
			FileSystem.Data.WriteJson( AdminsPath, new AdminFile
			{
				Admins = new()
				{
					new AdminEntry { SteamId = 0, Group = Groups.SuperAdmin, Comment = "Впишите SteamID64 и перезапустите сервер. Группы: superadmin, admin, eventmaster" }
				}
			} );
		}

		try
		{
			var file = FileSystem.Data.ReadJson<AdminFile>( AdminsPath, new AdminFile() );
			foreach ( var entry in file.Admins.Where( x => x.SteamId != 0 && !string.IsNullOrWhiteSpace( x.Group ) ) )
			{
				_groups[entry.SteamId] = entry.Group.Trim().ToLowerInvariant();
			}
		}
		catch ( Exception e )
		{
			Log.Error( $"[MilitaryRP] {AdminsPath} is not valid JSON: {e.Message}" );
		}

		Log.Info( $"[MilitaryRP] Loaded {_groups.Count} staff entries." );
	}

	public static string GetGroup( Connection connection )
	{
		if ( connection is null ) return null;

		// Whoever hosts a listen server owns it.
		if ( connection.IsHost && !Networking.IsDedicatedServer ) return Groups.SuperAdmin;

		return _groups.GetValueOrDefault( connection.SteamId.Value );
	}

	public static bool IsAdmin( Connection connection )
	{
		var group = GetGroup( connection );
		return group is Groups.SuperAdmin or Groups.Admin;
	}

	public static bool IsEventMaster( Connection connection )
	{
		return IsAdmin( connection ) || GetGroup( connection ) == Groups.EventMaster;
	}

	/// <summary>
	/// 3 superadmin, 2 admin, 1 eventmaster, 0 player.
	/// </summary>
	public static int Level( Connection connection ) => GetGroup( connection ) switch
	{
		Groups.SuperAdmin => 3,
		Groups.Admin => 2,
		Groups.EventMaster => 1,
		_ => 0
	};

	/// <summary>
	/// May <paramref name="caller"/> use punishments (kick, ban, slay, strip) on <paramref name="target"/>?
	/// Staff can't be punished by staff of the same or a lower group; superadmins can do anything.
	/// </summary>
	public static bool Outranks( Connection caller, Connection target )
	{
		if ( caller is null ) return false;
		if ( target is null || target == caller ) return true;

		var callerLevel = Level( caller );
		return callerLevel == 3 || callerLevel > Level( target );
	}

	/// <summary>
	/// Can <paramref name="caller"/> put <paramref name="target"/> into this unit / rank / service?
	/// Returns null when allowed, otherwise the reason (shown to the caller).
	/// </summary>
	public static string CheckAssign( Connection caller, Soldier target, UnitDefinition unit, RankDefinition rank, ServiceDefinition service )
	{
		if ( unit is null ) return "Нет такого подразделения";
		if ( rank is null ) return "Нет такого звания в этом подразделении";
		if ( unit.HasServices && service is null ) return "Укажите службу подразделения";
		if ( !unit.HasServices && service is not null ) return "У подразделения нет служб";

		var joining = target.UnitId != unit.Id;
		if ( joining && unit.MaxMembers > 0 )
		{
			var members = Soldier.All.Count( x => x.UnitId == unit.Id );
			if ( members >= unit.MaxMembers ) return $"В подразделении нет мест ({unit.MaxMembers})";
		}

		// Admins can do anything else.
		if ( IsAdmin( caller ) ) return null;

		// Event masters can move people into and out of the event side (OPFOR) only.
		if ( IsEventMaster( caller ) && (unit.IsEvent || (target.Unit?.IsEvent ?? false)) ) return null;

		if ( unit.IsEvent ) return "Только администрация или ивентеры";

		// Officers: inside their own unit, below their own rank.
		var officer = Soldier.FindByConnection( caller );
		if ( officer is null || !officer.IsOfficer ) return "Недостаточно прав";
		if ( officer == target ) return "Нельзя менять звание самому себе";
		if ( officer.UnitId != unit.Id ) return "Можно назначать только в своё подразделение";

		var officerRank = officer.RankIndex;
		if ( UnitCatalog.GetRankIndex( unit, rank.Id ) >= officerRank ) return "Можно присвоить только звание ниже своего";

		if ( joining )
		{
			// Recruiting: only from the default (conscript) unit, and only if the level is high enough.
			if ( !(target.Unit?.IsDefault ?? true) ) return "Перевод из другого подразделения — через администрацию";
			if ( target.CharacterLevel < unit.RequiredLevel ) return $"Нужен уровень {unit.RequiredLevel}";
		}
		else if ( target.RankIndex >= officerRank )
		{
			return "Звание бойца не ниже вашего";
		}

		return null;
	}
}
