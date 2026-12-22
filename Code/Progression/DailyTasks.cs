namespace MilitaryRP;

/// <summary>
/// Daily tasks and activity counters. Host only, except <see cref="View"/> which the menu reads.
///
/// Every player gets <see cref="TasksConfig.TasksPerDay"/> tasks a day, picked for his unit and level
/// from config/tasks.json. Game code reports what a player did with <see cref="Count"/>; that adds
/// to his statistics and moves matching tasks. Finishing all tasks of a day keeps the streak going,
/// and while the streak is on rewards are multiplied (×1.5 by default).
/// </summary>
public static class DailyTasks
{
	/// <summary>
	/// Counter types a task can use, with the name shown in the statistics.
	/// </summary>
	public static readonly Dictionary<string, string> Types = new()
	{
		[Kill] = "Уничтожено противников",
		[Heal] = "Вылечено здоровья сослуживцам",
		[Resupply] = "Пополнено боекомплектов",
		[Cuff] = "Задержано (наручники)",
		[Arrest] = "Отправлено в изолятор",
		[Throw] = "Брошено гранат",
		[Plant] = "Установлено зарядов и растяжек",
		[Rocket] = "Выпущено ракет",
		[Repair] = "Отремонтировано техники (прочность)",
		[Drive] = "Проехано за рулём, м",
		[Fly] = "Пролётано за штурвалом, м",
		[Destroy] = "Уничтожено вражеской техники",
		[Operation] = "Выполнено операций",
		[Supply] = "Привезено на базу, ед.",
		[Report] = "Докладов по рации",
		[Command] = "Отдано строевых команд",
		[Gesture] = "Жестов",
		[Roleplay] = "RP-действий (/me, /do, /try)",
		[Play] = "Минут на службе",
	};

	public const string Kill = "kill";
	public const string Heal = "heal";
	public const string Resupply = "resupply";
	public const string Cuff = "cuff";
	public const string Arrest = "arrest";
	public const string Throw = "throw";
	public const string Plant = "plant";
	public const string Rocket = "rocket";
	public const string Repair = "repair";
	public const string Drive = "drive";
	public const string Fly = "fly";
	public const string Destroy = "destroy";
	public const string Operation = "operation";
	public const string Supply = "supply";
	public const string Report = "report";
	public const string Command = "command";
	public const string Gesture = "gesture";
	public const string Roleplay = "rp";
	public const string Play = "play";

	/// <summary>
	/// Counters that are not task types: kept by this class itself.
	/// </summary>
	public const string TasksDone = "tasks";
	public const string DaysAllDone = "alldays";

	public static readonly Dictionary<string, string> ExtraStats = new()
	{
		[TasksDone] = "Выполнено заданий",
		[DaysAllDone] = "Дней со всеми заданиями",
	};

	static TasksConfig Config => TasksCatalog.Config;

	static RealTimeSince _sincePlayMinute;

	/// <summary>
	/// Day number in the server's time zone; tasks change when it does.
	/// </summary>
	public static int Today => DayOf( DateTime.UtcNow );

	static int DayOf( DateTime utc ) => (int)(utc.AddHours( Config.TimeZoneOffsetHours ).Date.Ticks / TimeSpan.TicksPerDay);

	/// <summary>
	/// Time left until the next set of tasks.
	/// </summary>
	public static TimeSpan UntilNextDay
	{
		get
		{
			var local = DateTime.UtcNow.AddHours( Config.TimeZoneOffsetHours );
			return local.Date.AddDays( 1 ) - local;
		}
	}

	// ---------- host ----------

	/// <summary>
	/// Called from <see cref="GameManager"/> every fixed update on the host: minutes on duty,
	/// and new tasks for everyone after midnight.
	/// </summary>
	public static void Tick()
	{
		if ( !Networking.IsHost || _sincePlayMinute < 60f ) return;
		_sincePlayMinute = 0;

		foreach ( var soldier in Soldier.All.ToArray() )
			Count( soldier, Play );
	}

	/// <summary>
	/// The player did something: add to his statistics and move his tasks.
	/// </summary>
	public static void Count( Soldier soldier, string type, long amount = 1 )
	{
		var record = soldier?.Record;
		if ( !Networking.IsHost || record is null || soldier.IsBot || amount <= 0 || string.IsNullOrEmpty( type ) ) return;

		record.Stats ??= new();
		record.Stats[type] = record.Stats.GetValueOrDefault( type ) + amount;

		EnsureToday( soldier, sync: false );

		var multiplier = Multiplier( record );
		var finished = false;

		foreach ( var task in record.Daily.Tasks )
		{
			if ( task.Done ) continue;

			var def = TasksCatalog.Get( task.Id );
			if ( def is null || def.Type != type ) continue;

			task.Progress = (int)Math.Min( def.Amount, task.Progress + amount );
			if ( task.Progress < def.Amount ) continue;

			task.Done = true;
			finished = true;
			record.Stats[TasksDone] = record.Stats.GetValueOrDefault( TasksDone ) + 1;
			RewardTask( soldier, def, multiplier );
		}

		if ( finished ) CheckAllDone( soldier, multiplier );

		soldier.ApplyProgress();
		if ( finished ) GameManager.Instance?.SaveSoldier( soldier );
	}

	/// <summary>
	/// Rolls a new set of tasks when the day has changed (or the player has none yet).
	/// </summary>
	public static void EnsureToday( Soldier soldier, bool sync = true )
	{
		var record = soldier?.Record;
		if ( !Networking.IsHost || record is null ) return;

		var today = Today;
		if ( record.Daily is { } daily && daily.Day == today && daily.Tasks is not null ) return;

		record.Daily = new DailyTasksRecord
		{
			Day = today,
			Tasks = Pick( record, Config.TasksPerDay, new HashSet<string>(), new HashSet<string>() )
				.Select( x => new DailyTaskProgress { Id = x } )
				.ToList()
		};

		// The streak is lost once a whole day is missed.
		if ( record.LastAllDoneDay < today - 1 ) record.TaskStreak = 0;

		if ( sync ) soldier.ApplyProgress();
	}

	/// <summary>
	/// Staff: give the player a fresh set of tasks for today.
	/// </summary>
	public static void Reset( Soldier soldier )
	{
		var record = soldier?.Record;
		if ( !Networking.IsHost || record is null ) return;

		record.Daily = null;
		EnsureToday( soldier );
		GameManager.Instance?.SaveSoldier( soldier );
	}

	/// <summary>
	/// The player swaps his unfinished tasks for new ones, once a day, for money.
	/// </summary>
	[Rpc.Host]
	public static void RequestReroll()
	{
		var caller = Rpc.Caller;
		var soldier = Soldier.FindByConnection( caller );
		var record = soldier?.Record;
		if ( record is null || soldier.IsBot ) return;

		EnsureToday( soldier, sync: false );
		var daily = record.Daily;
		var price = Config.RerollPrice;

		if ( price < 0 ) { Notify.Send( caller, "Замена заданий отключена" ); return; }
		if ( daily.Rerolled ) { Notify.Send( caller, "Задания уже меняли сегодня" ); return; }

		var open = daily.Tasks.Where( x => !x.Done ).ToList();
		if ( open.Count == 0 ) { Notify.Send( caller, "Все задания уже выполнены" ); return; }

		if ( record.Credits < price )
		{
			Notify.Send( caller, $"Не хватает денег: замена стоит {ProgressionCatalog.FormatMoney( price )}" );
			return;
		}

		var keepIds = daily.Tasks.Select( x => x.Id ).ToHashSet();
		var keepTypes = daily.Tasks.Where( x => x.Done ).Select( x => TasksCatalog.Get( x.Id )?.Type ).Where( x => x is not null ).ToHashSet();
		var fresh = Pick( record, open.Count, keepIds, keepTypes );

		if ( fresh.Count == 0 ) { Notify.Send( caller, "Других заданий для вашего подразделения нет" ); return; }

		// Unfinished tasks are swapped one for one; if the pool ran short, the rest stay.
		for ( int i = 0; i < fresh.Count; i++ )
		{
			open[i].Id = fresh[i];
			open[i].Progress = 0;
		}

		daily.Rerolled = true;
		if ( price > 0 ) Progression.GiveMoney( soldier, -price, "замена заданий" );

		soldier.ApplyProgress();
		Notify.Send( caller, "Задания заменены" );
		GameManager.Instance?.SaveSoldier( soldier );
	}

	/// <summary>
	/// Up to <paramref name="count"/> task ids for the player, different types where possible.
	/// </summary>
	static List<string> Pick( PlayerRecord record, int count, HashSet<string> excludeIds, HashSet<string> usedTypes )
	{
		var pool = Config.Tasks
			.Where( x => x.Weight > 0 && Types.ContainsKey( x.Type ?? "" ) )
			.Where( x => !excludeIds.Contains( x.Id ) && x.FitsFor( record.UnitId, record.CharacterLevel ) )
			.ToList();

		var types = new HashSet<string>( usedTypes );
		var picked = new List<string>();

		while ( picked.Count < count && pool.Count > 0 )
		{
			var candidates = pool.Where( x => !types.Contains( x.Type ) ).ToList();
			if ( candidates.Count == 0 ) candidates = pool;

			var roll = Random.Shared.NextSingle() * candidates.Sum( x => x.Weight );
			var choice = candidates[^1];
			foreach ( var candidate in candidates )
			{
				roll -= candidate.Weight;
				if ( roll <= 0 ) { choice = candidate; break; }
			}

			picked.Add( choice.Id );
			types.Add( choice.Type );
			pool.Remove( choice );
		}

		return picked;
	}

	/// <summary>
	/// Days in a row with all tasks done, counted up to yesterday (today's tasks don't count yet).
	/// </summary>
	static int StreakBeforeToday( PlayerRecord record )
	{
		var today = Today;
		if ( record.LastAllDoneDay == today ) return Math.Max( 0, record.TaskStreak - 1 );
		if ( record.LastAllDoneDay == today - 1 ) return record.TaskStreak;
		return 0;
	}

	/// <summary>
	/// Current streak as shown to the player: 0 once a day was missed.
	/// </summary>
	static int CurrentStreak( PlayerRecord record )
		=> record.LastAllDoneDay >= Today - 1 ? record.TaskStreak : 0;

	static float Multiplier( PlayerRecord record )
		=> StreakBeforeToday( record ) >= Config.StreakMinDays ? Config.StreakMultiplier : 1f;

	static void RewardTask( Soldier soldier, TaskDefinition def, float multiplier )
	{
		var bonus = multiplier > 1f ? $" (серия ×{multiplier:0.##})" : "";
		Notify.Send( soldier.OwnerConnection, $"Задание выполнено: {def.Describe()}{bonus}" );
		GiveReward( soldier, def.Xp, def.Money, multiplier, "за задание" );
	}

	static void CheckAllDone( Soldier soldier, float multiplier )
	{
		var record = soldier.Record;
		var daily = record.Daily;
		if ( daily.AllDoneRewarded || daily.Tasks.Count == 0 || daily.Tasks.Any( x => !x.Done ) ) return;

		daily.AllDoneRewarded = true;

		var today = Today;
		if ( record.LastAllDoneDay != today )
		{
			record.TaskStreak = record.LastAllDoneDay == today - 1 ? record.TaskStreak + 1 : 1;
			record.LastAllDoneDay = today;
			record.BestTaskStreak = Math.Max( record.BestTaskStreak, record.TaskStreak );
			record.Stats[DaysAllDone] = record.Stats.GetValueOrDefault( DaysAllDone ) + 1;
		}

		Notify.Send( soldier.OwnerConnection, $"Все задания дня выполнены! Серия: {record.TaskStreak} дн." );
		GiveReward( soldier, Config.AllDoneXp, Config.AllDoneMoney, multiplier, "за все задания дня" );

		if ( record.TaskStreak >= Config.StreakMinDays && Config.StreakMultiplier > 1f )
			Notify.Send( soldier.OwnerConnection, $"Завтра награды за задания ×{Config.StreakMultiplier:0.##}, если не прервёте серию" );
	}

	static void GiveReward( Soldier soldier, int xp, int money, float multiplier, string reason )
	{
		var totalXp = (long)MathF.Round( xp * multiplier );
		var totalMoney = (long)MathF.Round( money * multiplier );

		if ( totalXp > 0 ) Progression.GiveXp( soldier, totalXp, reason );
		if ( totalMoney > 0 ) Progression.GiveMoney( soldier, totalMoney, reason );
	}

	// ---------- sync ----------

	/// <summary>
	/// Host: "day,streak,bonus,rerolled,best;id:progress:done;..." for <see cref="Soldier.TaskState"/>.
	/// </summary>
	public static string BuildState( PlayerRecord record )
	{
		var daily = record?.Daily;
		if ( daily?.Tasks is null ) return "";

		var head = $"{daily.Day},{CurrentStreak( record )},{(Multiplier( record ) > 1f ? 1 : 0)},{(daily.Rerolled ? 1 : 0)},{record.BestTaskStreak}";
		var tasks = daily.Tasks.Select( x => $"{x.Id}:{x.Progress}:{(x.Done ? 1 : 0)}" );
		return string.Join( ";", tasks.Prepend( head ) );
	}

	/// <summary>
	/// Host: "kill:12,heal:340,..." for <see cref="Soldier.StatCounters"/>.
	/// </summary>
	public static string BuildStats( PlayerRecord record )
		=> string.Join( ",", (record?.Stats ?? new()).Where( x => x.Value > 0 ).Select( x => $"{x.Key}:{x.Value}" ) );

	/// <summary>
	/// Today's tasks as the menu sees them, parsed from <see cref="Soldier.TaskState"/>.
	/// </summary>
	public sealed class View
	{
		public int Day;
		public int Streak;
		public int BestStreak;
		public bool BonusActive;
		public bool Rerolled;
		public List<Entry> Tasks = new();

		public bool AllDone => Tasks.Count > 0 && Tasks.All( x => x.Done );
		public bool IsToday => Day == Today;

		public sealed class Entry
		{
			public string Id;
			public TaskDefinition Definition;
			public int Progress;
			public bool Done;

			public int Amount => Math.Max( 1, Definition?.Amount ?? 1 );
			public float Fraction => Done ? 1f : Math.Clamp( Progress / (float)Amount, 0f, 1f );
			public string Text => Definition?.Describe() ?? Id;
		}

		public static View Parse( string text )
		{
			var view = new View();
			var parts = (text ?? "").Split( ';', StringSplitOptions.RemoveEmptyEntries );
			if ( parts.Length == 0 ) return view;

			var head = parts[0].Split( ',' );
			if ( head.Length > 0 ) int.TryParse( head[0], out view.Day );
			if ( head.Length > 1 ) int.TryParse( head[1], out view.Streak );
			if ( head.Length > 2 ) view.BonusActive = head[2] == "1";
			if ( head.Length > 3 ) view.Rerolled = head[3] == "1";
			if ( head.Length > 4 ) int.TryParse( head[4], out view.BestStreak );

			foreach ( var part in parts.Skip( 1 ) )
			{
				var fields = part.Split( ':' );
				if ( fields.Length < 3 ) continue;

				int.TryParse( fields[1], out var progress );
				view.Tasks.Add( new Entry
				{
					Id = fields[0],
					Definition = TasksCatalog.Get( fields[0] ),
					Progress = progress,
					Done = fields[2] == "1"
				} );
			}

			return view;
		}
	}
}
