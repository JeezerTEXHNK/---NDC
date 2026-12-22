namespace MilitaryRP;

/// <summary>
/// The operation going on right now. One object on the host, seen by everyone: the HUD and the F1 tab read it.
/// Rules and rewards come from config/operations.json, places from the <see cref="OperationPoint"/>s in the scene.
/// </summary>
[Title( "Operation" ), Category( "Military RP" ), Icon( "flag" )]
public sealed class Operation : Component
{
	public enum Stages { None, Preparing, Running }

	static Operation _instance;
	public static Operation Instance => _instance.IsValid() ? _instance : null;

	[Sync( SyncFlags.FromHost )] public Stages Stage { get; private set; }
	[Sync( SyncFlags.FromHost )] public string ModeId { get; private set; }
	[Sync( SyncFlags.FromHost )] public int SecondsLeft { get; private set; }

	/// <summary>
	/// What to do now, for the HUD.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public string Objective { get; private set; }
	[Sync( SyncFlags.FromHost )] public string TargetTitle { get; private set; }
	[Sync( SyncFlags.FromHost )] public Vector3 TargetPosition { get; private set; }

	/// <summary>
	/// Points taken or waves started, out of <see cref="Steps"/>.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public int Step { get; private set; }
	[Sync( SyncFlags.FromHost )] public int Steps { get; private set; }

	/// <summary>
	/// 0..100: how far the point is taken (in a defence: by the enemy).
	/// </summary>
	[Sync( SyncFlags.FromHost )] public int Progress { get; private set; }
	[Sync( SyncFlags.FromHost )] public bool Contested { get; private set; }
	[Sync( SyncFlags.FromHost )] public int EnemiesLeft { get; private set; }
	[Sync( SyncFlags.FromHost )] public int CooldownLeft { get; private set; }

	/// <summary>
	/// Character number of whoever started it, 0 = the server.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public int StartedBy { get; private set; }

	public bool IsActive => Stage != Stages.None;
	public OperationMode Mode => OperationCatalog.Get( ModeId );

	static OperationConfig Config => OperationCatalog.Config;

	protected override void OnEnabled() => _instance = this;

	protected override void OnDisabled()
	{
		if ( _instance == this ) _instance = null;
	}

	// ---------- who may start ----------

	/// <summary>
	/// Null when this soldier may start an operation now, otherwise the reason. Same answer on the client and the host.
	/// </summary>
	public string CheckStart( Soldier soldier )
	{
		if ( IsActive ) return "Операция уже идёт";
		if ( soldier.IsValid() && soldier.IsStaffEventMaster ) return null;
		if ( CooldownLeft > 0 ) return $"Следующая операция через {CooldownLeft} с";
		if ( !soldier.IsValid() || soldier.IsRestrained ) return "Сейчас нельзя";
		if ( soldier.IsOpfor || soldier.Unit is not { IsDefault: false } ) return "Операции начинают военнослужащие подразделений";
		if ( soldier.IsOfficer ) return null;

		var officer = Soldier.All.Any( x => !x.IsBot && x.IsOfficer && !x.IsOpfor );
		return Config.AnyoneWithoutOfficers && !officer ? null : "Операцию начинает офицер";
	}

	public bool CanStop( Soldier soldier )
		=> IsActive && soldier.IsValid() && (soldier.IsStaffEventMaster || (StartedBy != 0 && soldier.CharacterNumber == StartedBy));

	[Rpc.Host]
	public static void RequestStart( string modeId )
	{
		var soldier = Soldier.FindByConnection( Rpc.Caller );
		var operation = Instance;
		if ( operation is null || !soldier.IsValid() ) return;

		var error = operation.CheckStart( soldier ) ?? operation.Begin( OperationCatalog.Get( modeId ), soldier.CharacterNumber );
		if ( error is not null )
		{
			Notify.Send( Rpc.Caller, error );
			return;
		}

		Log.Info( $"[MilitaryRP] {soldier} начал операцию: {operation.Mode?.Name}" );
	}

	[Rpc.Host]
	public static void RequestStop()
	{
		var soldier = Soldier.FindByConnection( Rpc.Caller );
		if ( Instance is not { } operation || !operation.CanStop( soldier ) )
		{
			Notify.Send( Rpc.Caller, "Остановить операцию может тот, кто её начал, или ведущий" );
			return;
		}

		Log.Info( $"[MilitaryRP] {soldier} остановил операцию: {operation.Mode?.Name}" );
		operation.Cancel();
	}

	[ConCmd( "mrp_operation" )]
	public static void StartCmd( string modeId ) => RequestStart( modeId );

	[ConCmd( "mrp_operation_stop" )]
	public static void StopCmd() => RequestStop();

	// ---------- host: state ----------

	readonly record struct Order( NpcType Type, Vector3 Position, NpcSoldier.Orders Kind, Vector3 Home, float Radius, float Leash, bool Commander );

	readonly Queue<Order> _queue = new();
	readonly List<NpcSoldier> _squad = new();
	readonly List<NpcSoldier> _leftovers = new();
	readonly Dictionary<int, float> _scores = new();

	List<OperationPoint> _points = new();
	OperationPoint _target;
	NpcSoldier _commander;
	float _capture;
	int _helpLeft;
	int _waveSize;
	TimeUntil _stageEnds;
	TimeUntil _nextStep;
	TimeUntil _nextSpawn;
	TimeSince _sinceTick;
	TimeSince _sinceSecond;
	TimeSince _idle;
	TimeUntil _cooldown;
	TimeUntil _clearLeftovers;
	string _lastMode;

	static List<Soldier> Players => Soldier.All.Where( x => !x.IsBot ).ToList();
	static bool Alive( Soldier soldier ) => soldier.IsValid() && soldier.GetComponent<SoldierHealth>() is { IsDead: false };

	/// <summary>
	/// Host: starts the operation. Returns the reason when it can't.
	/// </summary>
	public string Begin( OperationMode mode, int startedBy )
	{
		if ( !Networking.IsHost ) return "Только на сервере";
		if ( mode is null ) return "Нет такой операции";
		if ( IsActive ) return "Операция уже идёт";

		_points = OperationPoint.All( mode.Kind switch
		{
			OperationMode.Offensive => OperationPoint.PointKind.Capture,
			OperationMode.Defense => OperationPoint.PointKind.BaseCore,
			_ => OperationPoint.PointKind.Commander
		} );
		if ( _points.Count == 0 ) return "На этой карте нет точек для такой операции";

		RemoveLeftovers();
		_queue.Clear();
		_squad.Clear();
		_scores.Clear();
		_commander = null;
		_capture = 0;

		ModeId = mode.Id;
		_lastMode = mode.Id;
		StartedBy = startedBy;
		Stage = Stages.Preparing;
		Progress = 0;
		Contested = false;
		Step = 0;
		Steps = mode.Kind switch
		{
			OperationMode.Offensive => _points.Count,
			OperationMode.Defense => Math.Max( mode.Waves, 1 ),
			_ => 1
		};
		_stageEnds = Config.PrepareSeconds;
		SecondsLeft = (int)Config.PrepareSeconds;

		_target = mode.Kind == OperationMode.Elimination ? Game.Random.FromList( _points ) : _points[0];
		Aim( _target );
		Objective = mode.Kind == OperationMode.Defense ? "Займите оборону на базе" : "Возьмите оружие, технику и выдвигайтесь";

		switch ( mode.Kind )
		{
			case OperationMode.Offensive: DefendPoint( mode ); break;
			case OperationMode.Elimination: PlaceCommander( mode ); break;
		}

		Comms.Banner( $"Операция «{mode.Name}». {mode.Description}" );
		return null;
	}

	void Aim( OperationPoint point )
	{
		_target = point;
		TargetTitle = point.Title;
		TargetPosition = point.WorldPosition;
	}

	int EnemyCount( OperationMode mode )
	{
		var army = Players.Count( x => !x.IsOpfor && x.Unit is { IsDefault: false } );
		return Math.Clamp( (int)MathF.Round( mode.Enemies + mode.EnemiesPerPlayer * Math.Max( 0, army - 1 ) ), 1, Math.Max( mode.MaxEnemies, 1 ) );
	}

	// ---------- host: placing the enemy ----------

	/// <summary>
	/// A walkable place around the point, out of the players' sight if there is one.
	/// </summary>
	Vector3 PlaceNear( Vector3 middle, float radius )
	{
		var players = Players;
		var best = middle;
		var bestDistance = -1f;

		for ( var i = 0; i < 6; i++ )
		{
			if ( Scene.NavMesh.GetRandomPoint( middle, radius ) is not { } point ) continue;

			var distance = players.Count == 0 ? 10000f : players.Min( x => x.WorldPosition.Distance( point ) );
			if ( distance > 1200f ) return point;
			if ( distance <= bestDistance ) continue;

			bestDistance = distance;
			best = point;
		}

		return best;
	}

	void DefendPoint( OperationMode mode )
	{
		var count = EnemyCount( mode );
		var home = _target.WorldPosition;

		// Those who survived at the last point fall back to this one.
		foreach ( var npc in _squad.Where( x => x.IsValid() && x.IsAlive ) )
		{
			npc.GiveOrder( NpcSoldier.Orders.Attack, home, _target.Radius * 0.7f, 1500f );
			count--;
		}

		for ( var i = 0; i < count; i++ )
			_queue.Enqueue( new Order( NpcCatalog.Random(), PlaceNear( home, _target.Radius * 0.8f ), NpcSoldier.Orders.Guard, home, _target.Radius * 0.7f, 1500f, false ) );

		_helpLeft = mode.Reinforcements;
		_nextStep = mode.ReinforceSeconds;
	}

	void PlaceCommander( OperationMode mode )
	{
		var home = _target.WorldPosition;
		_queue.Enqueue( new Order( NpcCatalog.Get( "commander" ) ?? NpcCatalog.Random(), PlaceNear( home, 120f ), NpcSoldier.Orders.Guard, home, 150f, 500f, true ) );

		for ( var i = 0; i < EnemyCount( mode ); i++ )
			_queue.Enqueue( new Order( NpcCatalog.Random(), PlaceNear( home, _target.Radius ), NpcSoldier.Orders.Guard, home, _target.Radius, 1100f, false ) );
	}

	void SendAttackers( OperationPoint.PointKind from, int count, float radius )
	{
		var players = Players;
		var starts = OperationPoint.All( from );
		if ( starts.Count == 0 ) return;

		// Not right in front of somebody.
		var hidden = starts.Where( x => players.All( p => p.WorldPosition.Distance( x.WorldPosition ) > 1200f ) ).ToList();
		if ( hidden.Count > 0 ) starts = hidden;

		for ( var i = 0; i < count; i++ )
		{
			var start = Game.Random.FromList( starts );
			var place = Scene.NavMesh.GetRandomPoint( start.WorldPosition, start.Radius ) ?? start.WorldPosition;
			_queue.Enqueue( new Order( NpcCatalog.Random(), place, NpcSoldier.Orders.Attack, _target.WorldPosition, radius, 2500f, false ) );
		}
	}

	/// <summary>
	/// One soldier at a time, so a group doesn't make the server stutter.
	/// </summary>
	void SpawnNext()
	{
		if ( _queue.Count == 0 || _nextSpawn > 0 ) return;
		_nextSpawn = 0.15f;

		var order = _queue.Peek();
		var yaw = Rotation.LookAt( (order.Home - order.Position).WithZ( 0 ) + Vector3.Forward ).Yaw();
		var npc = NpcSoldier.Spawn( order.Type, order.Position, yaw, order.Kind, order.Home, order.Radius, order.Leash );
		if ( npc is null )
		{
			// Too many alive already (NPCs of an event, say): wait for room.
			_nextSpawn = 2f;
			return;
		}

		_queue.Dequeue();
		_squad.Add( npc );
		if ( order.Commander ) _commander = npc;
	}

	void RemoveLeftovers()
	{
		foreach ( var npc in _leftovers )
			if ( npc.IsValid() ) GameManager.Instance?.RemoveBot( npc.Soldier );

		_leftovers.Clear();
	}

	// ---------- host: every tick ----------

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;

		if ( _leftovers.Count > 0 && _clearLeftovers < 0 ) RemoveLeftovers();

		if ( !IsActive )
		{
			var wait = Math.Max( 0, (int)MathF.Ceiling( (float)_cooldown.Relative ) );
			if ( CooldownLeft != wait ) CooldownLeft = wait;
			AutoStart();
			return;
		}

		_idle = 0;
		SpawnNext();

		if ( _sinceTick < 0.25f ) return;
		var delta = Math.Min( (float)_sinceTick.Relative, 1f );
		_sinceTick = 0;

		var mode = Mode;
		if ( mode is null ) { Cancel(); return; }

		SecondsLeft = Math.Max( 0, (int)MathF.Ceiling( (float)_stageEnds.Relative ) );
		EnemiesLeft = _queue.Count + _squad.Count( x => x.IsValid() && x.IsAlive );
		CountPresence( mode );

		if ( Stage == Stages.Preparing )
		{
			// The clock starts early when the army is already there.
			if ( _stageEnds > 0 && (mode.Kind == OperationMode.Defense || !AnyoneNear( _target )) ) return;

			Stage = Stages.Running;
			_stageEnds = mode.Minutes * 60f;
			if ( mode.Kind == OperationMode.Defense ) NextWave( mode );
			else SetObjective( mode );
			return;
		}

		switch ( mode.Kind )
		{
			case OperationMode.Offensive: TickOffensive( mode, delta ); break;
			case OperationMode.Defense: TickDefense( mode, delta ); break;
			default: TickElimination( mode ); break;
		}
	}

	void AutoStart()
	{
		if ( Config.AutoStartMinutes <= 0 || Config.Modes.Count == 0 || _idle < Config.AutoStartMinutes * 60f ) return;

		// Look again in a minute if there are too few people.
		_idle = Config.AutoStartMinutes * 60f - 60f;
		if ( Players.Count( x => !x.IsOpfor && x.Unit is { IsDefault: false } ) < Config.AutoStartMinPlayers ) return;

		var modes = Config.Modes.Where( x => x.Id != _lastMode ).ToList();
		Begin( modes.Count > 0 ? Game.Random.FromList( modes ) : Config.Modes[0], 0 );
	}

	void SetObjective( OperationMode mode )
	{
		Objective = mode.Kind switch
		{
			OperationMode.Offensive => $"Захватите точку: {TargetTitle}",
			OperationMode.Defense => $"Удержите базу: волна {Step} из {Steps}",
			_ => $"Уничтожьте полевого командира: {TargetTitle}"
		};
	}

	static bool Inside( Soldier soldier, OperationPoint point )
	{
		var offset = soldier.WorldPosition - point.WorldPosition;
		return offset.WithZ( 0 ).Length <= point.Radius && MathF.Abs( offset.z ) < 500f;
	}

	static bool AnyoneNear( OperationPoint point )
		=> Soldier.All.Any( x => !x.IsOpfor && Alive( x ) && x.WorldPosition.Distance( point.WorldPosition ) < point.Radius + 1500f );

	/// <summary>
	/// Living soldiers of both sides on the point. Arrested ones don't count.
	/// </summary>
	static (int Army, int Enemy) CountOn( OperationPoint point )
	{
		var army = 0;
		var enemy = 0;

		foreach ( var soldier in Soldier.All )
		{
			if ( soldier.IsRestrained || !Inside( soldier, point ) || !Alive( soldier ) ) continue;
			if ( soldier.IsOpfor ) enemy++;
			else army++;
		}

		return (army, enemy);
	}

	/// <summary>
	/// Moves the capture towards the side with more people. Returns true once it is complete.
	/// </summary>
	bool Capture( OperationMode mode, int own, int other, float delta )
	{
		Contested = own > 0 && other > 0;

		// Two more soldiers than the enemy take it twice as fast; three times is the limit.
		var speed = own > other ? Math.Min( 1f + (own - other - 1) * 0.5f, 3f ) : own < other || own == 0 ? -0.5f : 0f;
		if ( Contested && speed > 0 ) speed *= 0.5f;

		_capture = Math.Clamp( _capture + speed * delta / Math.Max( mode.CaptureSeconds, 1f ), 0f, 1f );
		Progress = (int)(_capture * 100f);
		return _capture >= 1f;
	}

	void TickOffensive( OperationMode mode, float delta )
	{
		if ( _stageEnds <= 0 ) { Finish( false, "время вышло" ); return; }

		if ( _helpLeft > 0 && _nextStep < 0 )
		{
			_helpLeft--;
			_nextStep = mode.ReinforceSeconds;
			SendAttackers( OperationPoint.PointKind.EnemySpawn, mode.ReinforceCount, _target.Radius * 0.6f );
		}

		var (army, enemy) = CountOn( _target );
		if ( !Capture( mode, army, enemy, delta ) ) return;

		Step++;
		_capture = 0;
		Progress = 0;
		Contested = false;

		if ( Step >= Steps ) { Finish( true, "деревня взята" ); return; }

		StepReward( mode, $"за точку «{TargetTitle}»" );
		Comms.Banner( $"Точка «{TargetTitle}» взята. Следующая: «{_points[Step].Title}»" );
		Aim( _points[Step] );
		DefendPoint( mode );
		SetObjective( mode );
	}

	void NextWave( OperationMode mode )
	{
		if ( Step > 0 ) StepReward( mode, $"за волну {Step}" );

		Step++;
		_nextStep = mode.WaveSeconds;
		_waveSize = Math.Min( (int)MathF.Round( EnemyCount( mode ) * (1f + mode.WaveGrowth * (Step - 1)) ), Math.Max( mode.MaxEnemies, 1 ) );
		SendAttackers( OperationPoint.PointKind.BaseAttackSpawn, _waveSize, _target.Radius * 0.6f );
		SetObjective( mode );
		Comms.Banner( $"Противник идёт к базе: волна {Step} из {Steps}" );
	}

	void TickDefense( OperationMode mode, float delta )
	{
		var (army, enemy) = CountOn( _target );
		if ( Capture( mode, enemy, army, delta ) ) { Finish( false, "противник закрепился на базе" ); return; }

		if ( _stageEnds <= 0 ) { Finish( true, "база удержана" ); return; }

		if ( Step >= Steps )
		{
			if ( EnemiesLeft == 0 ) Finish( true, "все атаки отбиты" );
			return;
		}

		if ( _nextStep < 0 || EnemiesLeft <= _waveSize / 5 ) NextWave( mode );
	}

	void TickElimination( OperationMode mode )
	{
		if ( _commander is null )
		{
			// Still in the queue.
			return;
		}

		if ( !_commander.IsValid() ) { Cancel(); return; }
		if ( !_commander.IsAlive ) { Finish( true, "полевой командир уничтожен" ); return; }
		if ( _stageEnds <= 0 ) Finish( false, "командир ушёл" );
	}

	// ---------- host: score and rewards ----------

	void CountPresence( OperationMode mode )
	{
		if ( _sinceSecond < 1f ) return;
		_sinceSecond = 0;

		foreach ( var soldier in Players )
		{
			if ( soldier.IsRestrained || !Alive( soldier ) ) continue;
			if ( soldier.WorldPosition.Distance( TargetPosition ) <= mode.ZoneRadius ) AddScore( soldier, 1f );
		}
	}

	void AddScore( Soldier soldier, float amount )
	{
		if ( !soldier.IsValid() || soldier.IsBot ) return;
		_scores[soldier.CharacterNumber] = _scores.GetValueOrDefault( soldier.CharacterNumber ) + amount;
	}

	/// <summary>
	/// Host: an enemy was killed, by <see cref="Progression.OnDeath"/>.
	/// </summary>
	public static void OnKill( Soldier killer )
	{
		if ( Instance is { IsActive: true } operation ) operation.AddScore( killer, Config.KillScore );
	}

	void Reward( float xp, float money, string reason, bool armyWon )
	{
		foreach ( var (number, score) in _scores )
		{
			var soldier = Soldier.FindByNumber( number );
			if ( !soldier.IsValid() ) continue;

			var share = Math.Clamp( score / Math.Max( Config.MinScore, 1f ), 0f, 1f );
			if ( soldier.IsOpfor == armyWon ) share *= Config.LoseShare;

			var personalXp = (long)MathF.Round( xp * share );
			var personalMoney = (long)MathF.Round( money * share );
			if ( personalXp > 0 ) Progression.GiveXp( soldier, personalXp, reason );
			if ( personalMoney > 0 ) Progression.GiveMoney( soldier, personalMoney, reason );
		}
	}

	void StepReward( OperationMode mode, string reason )
	{
		if ( mode.StepXp > 0 || mode.StepMoney > 0 ) Reward( mode.StepXp, mode.StepMoney, reason, true );
	}

	void Finish( bool won, string why )
	{
		var mode = Mode;
		Reward( mode.Xp, mode.Money, $"за операцию «{mode.Name}»", won );

		var stock = "";
		if ( won )
		{
			foreach ( var (number, score) in _scores )
			{
				if ( score >= Config.MinScore && Soldier.FindByNumber( number ) is { IsOpfor: false } soldier )
					DailyTasks.Count( soldier, DailyTasks.Operation );
			}

			BaseSupplies.Add( mode.Fuel, mode.Ammo );
			if ( BaseSupplies.InUse ) stock = $" База получила топливо (+{mode.Fuel:0}) и боеприпасы (+{mode.Ammo:0}).";
		}

		Comms.Banner( $"Операция «{mode.Name}» {(won ? "выполнена" : "провалена")}: {why}.{stock}" );
		Log.Info( $"[MilitaryRP] Операция «{mode.Name}»: {(won ? "победа" : "поражение")}, {why}, участников: {_scores.Count}" );
		End( Config.CooldownSeconds );
	}

	void Cancel()
	{
		Comms.Banner( $"Операция «{Mode?.Name ?? ModeId}» отменена" );
		End( Math.Min( Config.CooldownSeconds, 15f ) );
	}

	void End( float cooldown )
	{
		Stage = Stages.None;
		ModeId = null;
		Objective = null;
		TargetTitle = null;
		StartedBy = 0;
		EnemiesLeft = 0;
		SecondsLeft = 0;
		Progress = 0;
		Contested = false;

		_queue.Clear();
		_leftovers.AddRange( _squad );
		_squad.Clear();
		_scores.Clear();
		_commander = null;
		_clearLeftovers = 30f;
		_cooldown = cooldown;
		_idle = 0;
	}
}