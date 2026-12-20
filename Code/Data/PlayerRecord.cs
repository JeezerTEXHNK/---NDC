namespace MilitaryRP;

/// <summary>
/// Everything we persist about a player between sessions. Lives on the host only;
/// clients see the synced copy on <see cref="Soldier"/>.
/// </summary>
public sealed class PlayerRecord
{
	/// <summary>
	/// Bump when the shape changes so old saves can be migrated.
	/// </summary>
	public int SchemaVersion { get; set; } = 1;

	public long SteamId { get; set; }

	/// <summary>
	/// Short in-game number shown on the scoreboard and military ID ("0053").
	/// </summary>
	public int CharacterNumber { get; set; }

	public string Nick { get; set; }
	public string Tags { get; set; }

	public string UnitId { get; set; }
	public string RankId { get; set; }
	public string ServiceId { get; set; }
	public string Duty { get; set; }

	public int CharacterLevel { get; set; } = 1;
	public long CharacterXp { get; set; }

	/// <summary>
	/// Level and XP are tracked separately for every unit the player has served in.
	/// </summary>
	public Dictionary<string, UnitProgress> UnitStats { get; set; } = new();

	/// <summary>
	/// Money (the currency sign comes from progression.json).
	/// </summary>
	public long Credits { get; set; }

	/// <summary>
	/// Kills of the other side (OPFOR vs army) and all deaths.
	/// </summary>
	public int Kills { get; set; }
	public int Deaths { get; set; }

	/// <summary>
	/// Medals and orders, in the order they were given.
	/// </summary>
	public List<AwardRecord> Awards { get; set; } = new();

	/// <summary>
	/// Perk id → level (config/character.json).
	/// </summary>
	public Dictionary<string, int> Perks { get; set; } = new();

	/// <summary>
	/// Time left in the detention cell. Survives a reconnect: leaving doesn't end an arrest.
	/// </summary>
	public float ArrestSecondsLeft { get; set; }
	public string ArrestReason { get; set; }

	/// <summary>
	/// Activity counters: type → total (see <see cref="DailyTasks.Types"/>).
	/// </summary>
	public Dictionary<string, long> Stats { get; set; } = new();

	/// <summary>
	/// Today's tasks. Replaced by a new set when the day changes.
	/// </summary>
	public DailyTasksRecord Daily { get; set; }

	/// <summary>
	/// Days in a row with every task done, and the last such day (<see cref="DailyTasks.Today"/>).
	/// </summary>
	public int TaskStreak { get; set; }
	public int BestTaskStreak { get; set; }
	public int LastAllDoneDay { get; set; }

	public DateTime FirstJoinUtc { get; set; }
	public DateTime LastSeenUtc { get; set; }
	public double PlaytimeSeconds { get; set; }

	public UnitProgress GetUnitProgress( string unitId )
	{
		if ( string.IsNullOrEmpty( unitId ) ) return null;

		UnitStats ??= new();
		if ( !UnitStats.TryGetValue( unitId, out var progress ) )
		{
			progress = new UnitProgress();
			UnitStats[unitId] = progress;
		}

		return progress;
	}
}

public sealed class UnitProgress
{
	public int Level { get; set; } = 1;
	public long Xp { get; set; }
}

public sealed class AwardRecord
{
	public string Id { get; set; }
	public string Reason { get; set; }
	public string GivenBy { get; set; }
	public DateTime GivenUtc { get; set; }
}

public sealed class DailyTasksRecord
{
	public int Day { get; set; }
	public List<DailyTaskProgress> Tasks { get; set; } = new();
	public bool AllDoneRewarded { get; set; }
	public bool Rerolled { get; set; }
}

public sealed class DailyTaskProgress
{
	public string Id { get; set; }
	public int Progress { get; set; }
	public bool Done { get; set; }
}
