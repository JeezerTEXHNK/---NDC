namespace MilitaryRP;

/// <summary>
/// Military identity of a player: number, nick, unit, rank. Sits on the player GameObject.
/// The host owns these values (SyncFlags.FromHost) and they are synced to everyone, so a client
/// can never promote itself by changing them locally.
/// </summary>
[Title( "Soldier" ), Category( "Military RP" ), Icon( "military_tech" )]
public sealed class Soldier : Component
{
	[Sync( SyncFlags.FromHost )] public long SteamIdValue { get; set; }
	[Sync( SyncFlags.FromHost )] public int CharacterNumber { get; set; }
	[Sync( SyncFlags.FromHost )] public string Nick { get; set; }
	[Sync( SyncFlags.FromHost )] public string UnitId { get; set; }
	[Sync( SyncFlags.FromHost )] public string RankId { get; set; }
	[Sync( SyncFlags.FromHost )] public string ServiceId { get; set; }
	[Sync( SyncFlags.FromHost )] public string Duty { get; set; }
	[Sync( SyncFlags.FromHost )] public int CharacterLevel { get; set; }
	[Sync( SyncFlags.FromHost )] public int UnitLevel { get; set; }
	[Sync( SyncFlags.FromHost )] public long CharacterXp { get; set; }
	[Sync( SyncFlags.FromHost )] public long UnitXp { get; set; }
	[Sync( SyncFlags.FromHost )] public long Credits { get; set; }
	[Sync( SyncFlags.FromHost )] public int Kills { get; set; }
	[Sync( SyncFlags.FromHost )] public int Deaths { get; set; }

	/// <summary>
	/// Award ids, comma separated, oldest first.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public string AwardIds { get; set; }

	/// <summary>
	/// Perk levels, "health:2,stamina:1" (see <see cref="Perks"/>).
	/// </summary>
	[Sync( SyncFlags.FromHost )] public string PerkLevels { get; set; }

	/// <summary>
	/// Today's tasks and the streak, see <see cref="DailyTasks.BuildState"/>.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public string TaskState { get; set; }

	/// <summary>
	/// Activity counters, "kill:12,heal:340".
	/// </summary>
	[Sync( SyncFlags.FromHost )] public string StatCounters { get; set; }

	string _parsedTasks;
	DailyTasks.View _taskView;

	/// <summary>
	/// Today's tasks, parsed from <see cref="TaskState"/>.
	/// </summary>
	public DailyTasks.View Tasks
	{
		get
		{
			var text = TaskState ?? "";
			if ( _taskView is null || text != _parsedTasks )
			{
				_parsedTasks = text;
				_taskView = DailyTasks.View.Parse( text );
			}

			return _taskView;
		}
	}

	string _parsedStats;
	readonly Dictionary<string, long> _stats = new();

	/// <summary>
	/// Value of an activity counter (<see cref="DailyTasks.Types"/>), 0 when never counted.
	/// </summary>
	public long Stat( string type )
	{
		var text = StatCounters ?? "";
		if ( text != _parsedStats )
		{
			_parsedStats = text;
			_stats.Clear();

			foreach ( var pair in text.Split( ',', StringSplitOptions.RemoveEmptyEntries ) )
			{
				var colon = pair.IndexOf( ':' );
				if ( colon <= 0 || !long.TryParse( pair[(colon + 1)..], out var value ) ) continue;
				_stats[pair[..colon]] = value;
			}
		}

		return _stats.GetValueOrDefault( type );
	}

	string _parsedPerks;
	readonly Dictionary<string, int> _perkLevels = new();

	/// <summary>
	/// Level of a perk, 0 when not taken.
	/// </summary>
	public int PerkLevel( string id )
	{
		ParsePerks();
		return _perkLevels.TryGetValue( id, out var level ) ? level : 0;
	}

	public int SpentPerkPoints
	{
		get
		{
			ParsePerks();
			return _perkLevels.Values.Sum();
		}
	}

	void ParsePerks()
	{
		var text = PerkLevels ?? "";
		if ( text == _parsedPerks ) return;

		_parsedPerks = text;
		_perkLevels.Clear();

		foreach ( var pair in text.Split( ',', StringSplitOptions.RemoveEmptyEntries ) )
		{
			var colon = pair.IndexOf( ':' );
			if ( colon <= 0 || !int.TryParse( pair[(colon + 1)..], out var level ) ) continue;
			_perkLevels[pair[..colon]] = level;
		}
	}

	/// <summary>
	/// In handcuffs: can't shoot, use equipment or take weapons, walks slowly.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public bool IsCuffed { get; set; }

	/// <summary>
	/// Seconds left in the detention cell, 0 = free.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public int ArrestSecondsLeft { get; set; }
	[Sync( SyncFlags.FromHost )] public string ArrestReason { get; set; }

	public bool IsArrested => ArrestSecondsLeft > 0;

	/// <summary>
	/// Escaped from the detention cell. Cleared by the next arrest.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public bool IsWanted { get; set; }

	/// <summary>
	/// A test bot spawned with mrp_bot: no connection, no input, never saved.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public bool IsBot { get; set; }

	/// <summary>
	/// A computer-controlled enemy (<see cref="NpcSoldier"/>): fights by himself, isn't listed among the players.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public bool IsNpc { get; set; }

	/// <summary>
	/// Cuffed or arrested: no weapons, no armory.
	/// </summary>
	public bool IsRestrained => IsCuffed || IsArrested;

	/// <summary>
	/// Military police: may send a cuffed soldier to the detention cell.
	/// </summary>
	public bool IsPolice => WeaponCatalog.Combat.PoliceUnits?.Contains( UnitId ) ?? false;

	public IEnumerable<AwardDefinition> Awards => (AwardIds ?? "")
		.Split( ',', StringSplitOptions.RemoveEmptyEntries )
		.Select( ProgressionCatalog.GetAward )
		.Where( x => x is not null );

	/// <summary>
	/// OPFOR (event units) and the army are enemies; kills between them give XP.
	/// </summary>
	public bool IsOpfor => Unit?.IsEvent ?? false;

	/// <summary>
	/// Positions (должности) available in the soldier's unit and service.
	/// </summary>
	public IReadOnlyList<string> AvailablePositions
	{
		get
		{
			var list = new List<string>();
			if ( Service?.Positions is { } servicePositions ) list.AddRange( servicePositions );
			if ( Unit?.Positions is { } unitPositions ) list.AddRange( unitPositions );
			return list;
		}
	}

	/// <summary>
	/// superadmin / admin / eventmaster, or empty. Lets the UI decide which buttons to show;
	/// the host checks permissions again on every action.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public string StaffGroup { get; set; }

	/// <summary>
	/// Seconds played in total, as of the last save. Shown in the military ID.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public double PlaytimeSeconds { get; set; }

	public bool IsStaffAdmin => StaffGroup is AdminSystem.Groups.SuperAdmin or AdminSystem.Groups.Admin;
	public bool IsStaffEventMaster => IsStaffAdmin || StaffGroup == AdminSystem.Groups.EventMaster;

	public string StaffTitle => StaffGroup switch
	{
		AdminSystem.Groups.SuperAdmin => "Главный администратор",
		AdminSystem.Groups.Admin => "Администратор",
		AdminSystem.Groups.EventMaster => "Ивент-мастер",
		_ => null
	};

	/// <summary>
	/// The persisted record. Only set on the host.
	/// </summary>
	public PlayerRecord Record { get; private set; }

	public UnitDefinition Unit => UnitCatalog.GetUnit( UnitId );
	public RankDefinition Rank => UnitCatalog.GetRank( Unit, RankId );
	public ServiceDefinition Service => Unit?.GetService( ServiceId );
	public int RankIndex => UnitCatalog.GetRankIndex( Unit, RankId );
	public bool IsOfficer => Rank?.IsOfficer ?? false;

	/// <summary>
	/// "0053"
	/// </summary>
	public string NumberText => CharacterNumber.ToString( "0000" );

	/// <summary>
	/// "501-й МСБ | Рядовой" or "ПБТ (Авиаэскадрилья) | Лейтенант"
	/// </summary>
	public string DisplayTitle
	{
		get
		{
			var unit = Unit?.ShortName ?? Unit?.Name ?? "—";
			if ( Service is not null ) unit += $" ({Service.Name})";
			return $"{unit} | {Rank?.Name ?? "—"}";
		}
	}

	public override string ToString() => $"{NumberText} {Nick} [{DisplayTitle}]";

	/// <summary>
	/// Host only: take values from the saved record and push them to clients.
	/// </summary>
	public void ApplyRecord( PlayerRecord record )
	{
		if ( !Networking.IsHost )
		{
			Log.Warning( "[MilitaryRP] ApplyRecord must run on the host" );
			return;
		}

		Record = record;
		SteamIdValue = record.SteamId;
		CharacterNumber = record.CharacterNumber;
		Nick = record.Nick;
		UnitId = record.UnitId;
		RankId = record.RankId;
		ServiceId = record.ServiceId;
		Duty = record.Duty;
		CharacterLevel = record.CharacterLevel;
		UnitLevel = record.GetUnitProgress( record.UnitId )?.Level ?? 1;
		DailyTasks.EnsureToday( this, sync: false );
		ApplyProgress();
		PlaytimeSeconds = record.PlaytimeSeconds;
		StaffGroup = AdminSystem.GetGroup( OwnerConnection ) ?? "";
	}

	/// <summary>
	/// Host only: push XP, money, stats and awards from the record to clients.
	/// Cheaper than <see cref="ApplyRecord"/>, used after every reward.
	/// </summary>
	public void ApplyProgress()
	{
		if ( !Networking.IsHost || Record is null ) return;

		var unitProgress = Record.GetUnitProgress( Record.UnitId );
		CharacterLevel = Record.CharacterLevel;
		CharacterXp = Record.CharacterXp;
		UnitLevel = unitProgress?.Level ?? 1;
		UnitXp = unitProgress?.Xp ?? 0;
		Credits = Record.Credits;
		Kills = Record.Kills;
		Deaths = Record.Deaths;
		AwardIds = string.Join( ",", (Record.Awards ?? new()).Select( x => x.Id ) );
		PerkLevels = string.Join( ",", (Record.Perks ?? new()).Where( x => x.Value > 0 ).Select( x => $"{x.Key}:{x.Value}" ) );
		TaskState = DailyTasks.BuildState( Record );
		StatCounters = DailyTasks.BuildStats( Record );
	}

	/// <summary>
	/// Moves the player. Runs on the owning client, because the owner controls the player's transform.
	/// </summary>
	[Rpc.Owner]
	public void TeleportTo( Vector3 position, Rotation rotation )
	{
		// Out of the vehicle first, or it would carry him along.
		if ( VehicleSeat.Of( this ).IsValid() ) GameObject.SetParent( null, true );

		WorldPosition = position;
		WorldRotation = rotation;

		var body = GetComponent<Rigidbody>();
		if ( body.IsValid() ) body.Velocity = Vector3.Zero;

		Transform.ClearInterpolation();
	}

	public static IEnumerable<Soldier> All => Game.ActiveScene?.GetAllComponents<Soldier>() ?? Enumerable.Empty<Soldier>();

	public static Soldier FindByNumber( int number ) => All.FirstOrDefault( x => x.CharacterNumber == number );

	public static Soldier FindBySteamId( long steamId ) => All.FirstOrDefault( x => x.SteamIdValue == steamId );

	/// <summary>
	/// The client that controls this soldier.
	/// </summary>
	public Connection OwnerConnection => GameObject.Network.Owner;

	/// <summary>
	/// Matched by network owner rather than SteamId, so two editor test instances
	/// on the same Steam account are still told apart.
	/// </summary>
	public static Soldier FindByConnection( Connection connection )
	{
		if ( connection is null ) return null;
		return All.FirstOrDefault( x => x.OwnerConnection == connection );
	}

	/// <summary>
	/// The soldier controlled by this client.
	/// </summary>
	public static Soldier Local => FindByConnection( Connection.Local );
}
