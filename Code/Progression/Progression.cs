namespace MilitaryRP;

/// <summary>
/// XP, levels, money and stats. Host only; values come from config/progression.json.
///
/// Sources: time on the server (every few minutes), salary by rank, kills of the other side,
/// awards and staff commands. Character level and the level in the current unit grow together.
/// </summary>
public static class Progression
{
	static RealTimeSince _sinceService;
	static RealTimeSince _sinceSalary;

	static ProgressionConfig Config => ProgressionCatalog.Config;

	/// <summary>
	/// Start the service / salary timers from now. Called when the host starts.
	/// </summary>
	public static void Reset()
	{
		_sinceService = 0;
		_sinceSalary = 0;
	}

	/// <summary>
	/// Called from <see cref="GameManager"/> every fixed update on the host.
	/// </summary>
	public static void Tick()
	{
		if ( !Networking.IsHost ) return;

		if ( Config.ServiceIntervalMinutes > 0 && _sinceService >= Config.ServiceIntervalMinutes * 60f )
		{
			_sinceService = 0;

			if ( Config.ServiceXp > 0 )
			{
				foreach ( var soldier in Soldier.All.ToArray() )
					GiveXp( soldier, Config.ServiceXp, "за службу" );
			}
		}

		if ( Config.SalaryIntervalMinutes > 0 && _sinceSalary >= Config.SalaryIntervalMinutes * 60f )
		{
			_sinceSalary = 0;

			foreach ( var soldier in Soldier.All.ToArray() )
			{
				var salary = Salary( soldier );
				if ( salary > 0 ) GiveMoney( soldier, salary, "жалованье" );
			}
		}
	}

	/// <summary>
	/// Salary for one pay period: base + per rank step, plus a bonus for officers.
	/// </summary>
	public static int Salary( Soldier soldier )
	{
		if ( !soldier.IsValid() ) return 0;

		var amount = Config.SalaryBase + Config.SalaryPerRank * Math.Max( 0, soldier.RankIndex );
		if ( soldier.IsOfficer ) amount += Config.SalaryOfficerBonus;
		return amount;
	}

	/// <summary>
	/// Adds XP to the character and to the current unit, handles level-ups.
	/// </summary>
	public static void GiveXp( Soldier soldier, long amount, string reason, bool notify = true )
	{
		var record = soldier?.Record;
		if ( !Networking.IsHost || record is null || amount <= 0 ) return;

		var oldLevel = record.CharacterLevel;
		record.CharacterXp += amount;
		record.CharacterLevel = AddLevels( record.CharacterLevel, record.CharacterXp, Config.MaxCharacterLevel, out var characterXp );
		record.CharacterXp = characterXp;

		var unit = record.GetUnitProgress( record.UnitId );
		var oldUnitLevel = unit?.Level ?? 1;
		if ( unit is not null )
		{
			unit.Xp += amount;
			unit.Level = AddLevels( unit.Level, unit.Xp, Config.MaxUnitLevel, out var unitXp );
			unit.Xp = unitXp;
		}

		var gained = record.CharacterLevel - oldLevel;
		var bonus = gained * Config.LevelUpMoney;
		if ( bonus > 0 ) record.Credits += bonus;

		soldier.ApplyProgress();

		var connection = soldier.OwnerConnection;
		if ( notify ) Notify.Send( connection, $"+{amount} опыта {reason}" );

		if ( gained > 0 )
		{
			var money = bonus > 0 ? $" (+{ProgressionCatalog.FormatMoney( bonus )})" : "";
			Notify.Send( connection, $"Новый уровень: {record.CharacterLevel}{money}" );
			Log.Info( $"[MilitaryRP] {soldier} достиг уровня {record.CharacterLevel}" );
		}

		if ( unit is not null && unit.Level > oldUnitLevel )
			Notify.Send( connection, $"Уровень в подразделении: {unit.Level}" );

		// Levels are worth a save right away, ordinary XP waits for the autosave.
		if ( gained > 0 || (unit?.Level ?? 0) > oldUnitLevel )
			GameManager.Instance?.SaveSoldier( soldier );
	}

	/// <summary>
	/// Turns accumulated XP into levels. Returns the new level; <paramref name="leftover"/> is the XP towards the next one.
	/// </summary>
	static int AddLevels( int level, long xp, int maxLevel, out long leftover )
	{
		level = Math.Max( 1, level );

		while ( level < maxLevel )
		{
			var need = ProgressionCatalog.XpToNext( level );
			if ( xp < need ) break;

			xp -= need;
			level++;
		}

		// Nothing to collect towards once the top level is reached.
		leftover = level >= maxLevel ? 0 : xp;
		return Math.Min( level, maxLevel );
	}

	/// <summary>
	/// Adds (or, with a negative amount, takes) money. Never goes below zero.
	/// </summary>
	public static void GiveMoney( Soldier soldier, long amount, string reason, bool notify = true )
	{
		var record = soldier?.Record;
		if ( !Networking.IsHost || record is null || amount == 0 ) return;

		record.Credits = Math.Max( 0, record.Credits + amount );
		soldier.ApplyProgress();

		if ( notify )
		{
			var sign = amount > 0 ? "+" : "";
			Notify.Send( soldier.OwnerConnection, $"{sign}{ProgressionCatalog.FormatMoney( amount )} {reason}" );
		}
	}

	/// <summary>
	/// Sets the character level directly (staff), XP towards the next level is reset.
	/// </summary>
	public static void SetLevel( Soldier soldier, int level )
	{
		var record = soldier?.Record;
		if ( !Networking.IsHost || record is null ) return;

		record.CharacterLevel = Math.Clamp( level, 1, Config.MaxCharacterLevel );
		record.CharacterXp = 0;
		soldier.ApplyProgress();
		GameManager.Instance?.SaveSoldier( soldier );
	}

	/// <summary>
	/// Called by <see cref="SoldierHealth.Die"/>: counts the death, and rewards the killer if the victim was an enemy.
	/// </summary>
	public static void OnDeath( Soldier victim, Soldier killer )
	{
		if ( !Networking.IsHost ) return;

		if ( victim?.Record is not null )
		{
			victim.Record.Deaths++;
			victim.ApplyProgress();
		}

		if ( !killer.IsValid() || killer == victim || killer.Record is null || !victim.IsValid() ) return;
		if ( killer.IsOpfor == victim.IsOpfor ) return;

		killer.Record.Kills++;
		killer.ApplyProgress();
		DailyTasks.Count( killer, DailyTasks.Kill );
		Operation.OnKill( killer );

		var share = victim.IsNpc ? Math.Clamp( NpcCatalog.Config.RewardShare, 0f, 1f ) : 1f;
		GiveXp( killer, (long)MathF.Round( Config.KillXp * share ), "за уничтожение противника" );
		GiveMoney( killer, (long)MathF.Round( Config.KillMoney * share ), "за уничтожение противника", notify: false );
	}
}
