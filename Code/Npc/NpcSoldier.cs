namespace MilitaryRP;

/// <summary>
/// The mind of a computer-controlled soldier. Runs on the host only; the body is an ordinary bot, so it is
/// shot, healed, dressed and shown exactly like a player.
///
/// He holds or patrols around <see cref="Home"/>, or advances on it (<see cref="Order"/>). He sees enemies in front of
/// him, hears shots, passes on what he knows, fires in bursts that get more accurate the longer he
/// watches a target, and looks for cover between bursts.
/// </summary>
[Title( "NPC Soldier" ), Category( "Military RP" ), Icon( "smart_toy" )]
public sealed class NpcSoldier : Component
{
	public enum Orders
	{
		/// <summary>Stay near Home, walk around it, chase enemies no further than Leash.</summary>
		Guard,

		/// <summary>Go to Home fighting on the way, then stay there.</summary>
		Attack
	}

	public Orders Order { get; private set; } = Orders.Guard;
	public Vector3 Home { get; private set; }
	public float HomeRadius { get; private set; } = 300;
	public float Leash { get; private set; } = 1500;

	public NpcType Type { get; private set; }
	public Soldier Soldier => GetComponent<Soldier>();
	public bool IsAlive => _health.IsValid() && !_health.IsDead;

	static readonly List<NpcSoldier> _all = new();
	public static IReadOnlyList<NpcSoldier> All => _all;
	public static int AliveCount => _all.Count( x => x.IsValid() && x.IsAlive );

	static NpcConfig Config => NpcCatalog.Config;

	SoldierHealth _health;
	PlayerController _controller;
	MilitaryWeapon _weapon;
	int _rocketsLeft;

	// ---------- setup ----------

	/// <summary>
	/// Host: a new NPC soldier, or null when there are too many already.
	/// </summary>
	public static NpcSoldier Spawn( NpcType type, Vector3 position, float yaw, Orders order, Vector3 home, float homeRadius = 300, float leash = 1500 )
	{
		if ( !Networking.IsHost || type is null || GameManager.Instance is null ) return null;
		if ( AliveCount >= Config.MaxAlive ) return null;

		var place = Game.ActiveScene.NavMesh.GetClosestPoint( position, 300f ) ?? position;
		var soldier = GameManager.Instance.SpawnNpc( type, new Transform( place + Vector3.Up * 2f, Rotation.FromYaw( yaw ) ) );
		var npc = soldier?.GetComponent<NpcSoldier>();
		if ( npc is null ) return null;

		npc.GiveOrder( order, home, homeRadius, leash );
		return npc;
	}

	/// <summary>
	/// Called by <see cref="GameManager.SpawnNpc"/> once the body exists on the network.
	/// </summary>
	public void Setup( NpcType type )
	{
		Type = type;
		_health = GetComponent<SoldierHealth>();
		_controller = GetComponent<PlayerController>();
		_health.MaxHealth = type.Health;
		_health.Health = type.Health;
		_rocketsLeft = type.Rockets;

		// Weapons aim along the camera in third person, and the only camera here is the host's own.
		_controller.ThirdPerson = false;
		_controller.HideBodyInFirstPerson = false;

		var weapons = type.Weapons.Select( WeaponCatalog.Get ).Where( x => x is not null ).ToList();
		var def = weapons.Count > 0 ? Game.Random.FromList( weapons ) : WeaponCatalog.Get( "ak47" );

		if ( Loadout.Give( Soldier, def, replace: true ) )
		{
			_weapon = Loadout.Weapons( Soldier ).FirstOrDefault( x => x.WeaponId == def.Id );
			GetComponent<BaseInventoryComponent>().Switch( _weapon );
		}

		_nextThink = Game.Random.Float( 0f, 0.3f );
	}

	public void GiveOrder( Orders order, Vector3 home, float radius, float leash )
	{
		Order = order;
		Home = home;
		HomeRadius = Math.Max( radius, 50f );
		Leash = Math.Max( leash, HomeRadius );
		_path = null;
		_wait = 0;
	}

	protected override void OnEnabled() => _all.Add( this );
	protected override void OnDisabled() => _all.Remove( this );

	// ---------- senses ----------

	Soldier _target;
	bool _visible;
	Vector3 _lastKnown;
	TimeSince _sinceSeen = 1000;
	TimeSince _watching;
	TimeUntil _reacted;
	TimeUntil _nextThink;
	TimeSince _sinceHurt = 1000;

	Vector3 Eye => _controller.EyePosition;
	bool Fighting => _target.IsValid() && _sinceSeen < Config.LoseTargetSeconds;

	static bool Alive( Soldier soldier ) => soldier.IsValid() && soldier.GetComponent<SoldierHealth>() is { IsDead: false };

	bool IsEnemy( Soldier other ) => other != Soldier && other.IsOpfor != Soldier.IsOpfor && !other.IsArrested;

	void LookAround()
	{
		if ( !Alive( _target ) ) _target = null;

		var forward = _controller.EyeAngles.ToRotation().Forward;
		var cone = MathF.Cos( MathX.DegreeToRadian( Config.VisionAngle * 0.5f ) );
		var alert = _sinceHurt < 4f || _sinceSeen < 6f;

		Soldier best = null;
		var checks = 0;

		var candidates = Soldier.All
			.Where( IsEnemy )
			.Select( x => (Soldier: x, Distance: x.WorldPosition.Distance( WorldPosition ) * (x == _target ? 0.7f : 1f)) )
			.Where( x => x.Distance < Config.VisionRange )
			.OrderBy( x => x.Distance );

		foreach ( var (soldier, distance) in candidates )
		{
			if ( !Alive( soldier ) ) continue;

			// Right behind him: noticed only up close or when he already knows there is a fight.
			var direction = (soldier.WorldPosition - WorldPosition).Normal;
			if ( !alert && distance > 180f && Vector3.Dot( forward, direction ) < cone ) continue;
			if ( ++checks > 5 ) break;
			if ( !CanSee( soldier ) ) continue;

			best = soldier;
			break;
		}

		if ( best is null )
		{
			_visible = false;
			return;
		}

		if ( best != _target || _sinceSeen > 3f )
		{
			_watching = 0;
			_reacted = Game.Random.Float( Config.ReactionMin, Config.ReactionMax ) / Skill;
			NewAimError();
		}

		_target = best;
		_visible = true;
		_lastKnown = best.WorldPosition;
		_sinceSeen = 0;

		foreach ( var friend in _all )
		{
			if ( friend != this && friend.WorldPosition.Distance( WorldPosition ) < Config.AlertRange )
				friend.Told( best, _lastKnown );
		}
	}

	float Skill => Math.Max( Type?.Skill ?? 1f, 0.1f );

	/// <summary>
	/// A straight line from his eyes to the enemy's chest or head, not through a wall or a smoke screen.
	/// </summary>
	bool CanSee( Soldier other )
	{
		var eye = Eye;
		var vehicle = VehicleSeat.Of( other )?.Vehicle;

		foreach ( var height in stackalloc float[] { 48f, 62f } )
		{
			var point = other.WorldPosition + Vector3.Up * height;
			var trace = Scene.Trace.Ray( eye, point )
				.IgnoreGameObjectHierarchy( GameObject )
				.WithoutTags( "trigger", "playerclip", SoldierHealth.DeadTag )
				.Run();

			var root = trace.GameObject?.Root;
			if ( trace.Hit && root != other.GameObject.Root && (!vehicle.IsValid() || root != vehicle.GameObject.Root) ) continue;
			if ( InSmoke( eye, point ) ) continue;
			return true;
		}

		return false;
	}

	bool InSmoke( Vector3 from, Vector3 to )
	{
		foreach ( var cloud in Scene.GetAllComponents<SmokeCloud>() )
		{
			var middle = cloud.WorldPosition + Vector3.Up * 60f;
			var line = to - from;
			var t = Math.Clamp( Vector3.Dot( middle - from, line ) / Math.Max( line.LengthSquared, 1f ), 0f, 1f );
			if ( (from + line * t).Distance( middle ) < cloud.Radius * 0.7f ) return true;
		}

		return false;
	}

	/// <summary>
	/// A comrade shouts where the enemy is.
	/// </summary>
	void Told( Soldier enemy, Vector3 where )
	{
		if ( !IsAlive || _visible || Fighting ) return;
		if ( Soldier.IsOpfor == enemy.IsOpfor ) return;

		_target = enemy;
		_lastKnown = where;
		_sinceSeen = 1;
	}

	/// <summary>
	/// Host: someone fired. Every enemy in earshot turns that way.
	/// </summary>
	public static void HearShot( Soldier shooter )
	{
		if ( !Networking.IsHost || _all.Count == 0 || !shooter.IsValid() ) return;

		foreach ( var npc in _all )
		{
			if ( npc.WorldPosition.Distance( shooter.WorldPosition ) < Config.HearingRange )
				npc.Told( shooter, shooter.WorldPosition + Vector3.Random.WithZ( 0 ) * 200f );
		}
	}

	/// <summary>
	/// Host: he was hit.
	/// </summary>
	public void OnHurt( Soldier attacker )
	{
		_sinceHurt = 0;
		if ( attacker.IsValid() ) Told( attacker, attacker.WorldPosition );

		// Get out of the line of fire.
		if ( _coverUntil < 0 ) SeekCover( mustHide: true );
	}

	// ---------- every frame ----------

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || Type is null ) return;

		if ( !IsAlive )
		{
			_controller.WishVelocity = Vector3.Zero;
			_deadFor += Time.Delta;
			if ( _deadFor > Config.CorpseSeconds ) GameManager.Instance?.RemoveBot( Soldier );
			return;
		}

		if ( Soldier.IsRestrained )
		{
			_controller.WishVelocity = Vector3.Zero;
			return;
		}

		if ( _nextThink < 0 )
		{
			_nextThink = Game.Random.Float( 0.2f, 0.35f );
			LookAround();
			Decide();
		}

		Aim();
		Shoot();
		Move();
	}

	float _deadFor;

	// ---------- decisions ----------

	TimeUntil _wait;
	TimeUntil _coverUntil;

	void Decide()
	{
		if ( Fighting )
		{
			DecideFight();
			return;
		}

		_target = null;
		_controller.UpdateDucking( false );

		var distance = Home.WithZ( 0 ).Distance( WorldPosition.WithZ( 0 ) );

		if ( Order == Orders.Attack && distance > HomeRadius )
		{
			if ( _path is null ) GoTo( Near( Home, HomeRadius * 0.6f ), Config.RunSpeed );
			return;
		}

		// On guard: a look around, a short walk, another look.
		if ( _path is not null || _wait > 0 ) return;
		_wait = Game.Random.Float( 4f, 11f );
		_idleYaw = Game.Random.Float( 0f, 360f );
		GoTo( Near( Home, HomeRadius ), distance > HomeRadius * 2f ? Config.RunSpeed : Config.WalkSpeed );
	}

	void DecideFight()
	{
		var distance = _lastKnown.Distance( WorldPosition );
		var fromHome = Home.Distance( WorldPosition );

		if ( _visible )
		{
			// Steady, low and still at a distance; on the move up close.
			_controller.UpdateDucking( _path is null && distance > 700f && _coverUntil > 0 );

			if ( distance > Config.FightRange && (Order == Orders.Attack || fromHome < Leash) )
			{
				if ( _path is null ) GoTo( Near( _lastKnown, Config.FightRange * 0.6f ), Config.RunSpeed );
				return;
			}

			if ( _coverUntil < 0 ) SeekCover( mustHide: _reloading );
			return;
		}

		_controller.UpdateDucking( false );
		if ( _path is not null || _coverUntil > 0 ) return;

		// Out of sight: attackers and guards on a long enough leash go and look, the rest wait with the gun up.
		if ( _sinceSeen > 2f && (Order == Orders.Attack || _lastKnown.Distance( Home ) < Leash) && distance > 150f )
			GoTo( Near( _lastKnown, 150f ), Config.RunSpeed );
	}

	/// <summary>
	/// Looks for a place nearby hidden from the enemy at knee height: a low wall, a crate, a corner.
	/// </summary>
	void SeekCover( bool mustHide )
	{
		_coverUntil = Game.Random.Float( 2.5f, 6f );

		var from = _lastKnown + Vector3.Up * 60f;
		Vector3? best = null;
		var bestScore = float.MaxValue;

		for ( var i = 0; i < 7; i++ )
		{
			if ( Scene.NavMesh.GetRandomPoint( WorldPosition, 450f ) is not { } point ) continue;

			var low = Blocked( from, point + Vector3.Up * 28f );
			var high = Blocked( from, point + Vector3.Up * 64f );
			var walk = point.Distance( WorldPosition );
			var score = walk * 0.5f + (low ? 0f : 500f) + (high == mustHide ? 0f : 220f);
			score += Math.Max( 0f, point.Distance( Home ) - Leash );

			// Attackers move up from cover to cover instead of settling down for a shootout.
			if ( Order == Orders.Attack ) score += point.Distance( Home ) * 1.2f;
			score += Math.Max( 0f, 250f - point.Distance( _lastKnown ) ) * 3f;
			if ( score >= bestScore ) continue;

			bestScore = score;
			best = point;
		}

		if ( best is { } cover ) GoTo( cover, Config.RunSpeed );
	}

	bool Blocked( Vector3 from, Vector3 to )
		=> Scene.Trace.Ray( from, to )
			.WithoutTags( "trigger", "playerclip", "player", GameManager.PlayerColliderTag, SoldierHealth.DeadTag )
			.Run().Hit;

	Vector3 Near( Vector3 point, float radius )
		=> Scene.NavMesh.GetRandomPoint( point, Math.Max( radius, 40f ) ) ?? Scene.NavMesh.GetClosestPoint( point, 600f ) ?? point;

	// ---------- moving ----------

	List<Vector3> _path;
	int _corner;
	float _speed;
	Vector3 _checkpoint;
	TimeSince _sinceCheckpoint;

	void GoTo( Vector3 point, float speed )
	{
		_path = null;

		var path = Scene.NavMesh.CalculatePath( new Sandbox.Navigation.CalculatePathRequest { Start = WorldPosition, Target = point } );
		if ( !path.IsValid || path.Points is not { Count: > 1 } ) return;

		_path = path.Points.Select( x => x.Position ).ToList();
		_corner = 1;
		_speed = speed;
		_checkpoint = WorldPosition;
		_sinceCheckpoint = 0;
	}

	void Move()
	{
		if ( _path is null )
		{
			_controller.WishVelocity = Vector3.Zero;
			return;
		}

		var to = (_path[_corner] - WorldPosition).WithZ( 0 );
		if ( to.Length < 22f )
		{
			if ( ++_corner >= _path.Count )
			{
				_path = null;
				_controller.WishVelocity = Vector3.Zero;
				return;
			}

			to = (_path[_corner] - WorldPosition).WithZ( 0 );
		}

		// Give way to comrades, so a group doesn't walk as one body.
		var aside = Vector3.Zero;
		foreach ( var other in _all )
		{
			if ( other == this ) continue;
			var gap = (WorldPosition - other.WorldPosition).WithZ( 0 );
			var length = gap.Length;
			if ( length is > 0.1f and < 55f ) aside += gap / length * (1f - length / 55f);
		}

		var speed = _visible && _reacted < 0 ? Math.Min( _speed, 170f ) : _speed;
		_controller.WishVelocity = (to.Normal + aside * 0.8f).Normal * speed;

		if ( _sinceCheckpoint < 1.5f ) return;

		// Hardly moved: something is in the way, choose another route next time he thinks.
		if ( WorldPosition.Distance( _checkpoint ) < 25f )
		{
			_path = null;
			_wait = 0.5f;
			if ( _controller.IsOnGround ) _controller.Jump( Vector3.Up * 240f );
		}

		_checkpoint = WorldPosition;
		_sinceCheckpoint = 0;
	}

	// ---------- aiming and shooting ----------

	float _idleYaw;
	Angles _error;
	int _burstLeft;
	TimeUntil _rest;
	bool _reloading;
	TimeUntil _reloaded;
	TimeUntil _nextRocket;

	void NewAimError()
	{
		var settled = Math.Clamp( _watching / Math.Max( Config.AimSettleSeconds, 0.1f ), 0f, 1f );
		var size = MathX.Lerp( Config.AimErrorStart, Config.AimErrorBest, settled ) / Skill;

		// A target on the run is harder to hit.
		var speed = _target.IsValid() ? _target.GetComponent<PlayerController>()?.Velocity.Length ?? 0f : 0f;
		size *= 1f + Math.Clamp( speed / 320f, 0f, 1f ) * 0.8f;

		_error = new Angles( Game.Random.Float( -size, size ) * 0.6f, Game.Random.Float( -size, size ), 0 );
	}

	void Aim()
	{
		Angles wanted;

		if ( Fighting )
		{
			var chest = _visible ? _target.WorldPosition + Vector3.Up * 46f : _lastKnown + Vector3.Up * 50f;
			wanted = Rotation.LookAt( chest - Eye ).Angles();
			if ( _visible ) wanted += _error;
		}
		else if ( _path is not null )
		{
			wanted = new Angles( 0, Rotation.LookAt( (_path[_corner] - WorldPosition).WithZ( 0 ) ).Yaw(), 0 );
		}
		else
		{
			wanted = new Angles( 0, _idleYaw, 0 );
		}

		var rotation = Rotation.Slerp( _controller.EyeAngles.ToRotation(), wanted.ToRotation(), Math.Clamp( Time.Delta * (Fighting ? 9f : 4f), 0f, 1f ) );
		_controller.EyeAngles = rotation.Angles().WithRoll( 0 );
	}

	void Shoot()
	{
		if ( !_weapon.IsValid() ) return;

		if ( _reloading )
		{
			if ( _reloaded > 0 ) return;
			_reloading = false;
			_weapon.Clip1 = _weapon.ClipMaxSize;
		}

		if ( _weapon.Clip1 <= 0 || (!Fighting && _weapon.Clip1 < _weapon.ClipMaxSize / 2) )
		{
			_reloading = true;
			_reloaded = Math.Max( _weapon.ReloadTime, 1f ) + 0.4f;
			return;
		}

		if ( !Fighting || !_visible || _reacted > 0 || _rest > 0 ) return;

		if ( _burstLeft <= 0 )
		{
			NewAimError();
			_burstLeft = Math.Max( 1, (int)(Game.Random.Int( Config.BurstMin, Config.BurstMax ) * (Type?.BurstScale ?? 1f)) );
			if ( !_weapon.PrimaryAutomatic ) _burstLeft = Math.Max( 1, _burstLeft / 2 );
			_rest = Game.Random.Float( Config.RestMin, Config.RestMax ) / Skill;
			return;
		}

		// Wait until the barrel is where it should be.
		var target = _target.WorldPosition + Vector3.Up * 46f;
		var forward = _controller.EyeAngles.ToRotation().Forward;
		if ( Vector3.Dot( forward, (target - Eye).Normal ) < 0.985f ) return;

		if ( VehicleSeat.Of( _target ) is { Protected: true } seat )
		{
			ShootVehicle( seat.Vehicle );
			return;
		}

		if ( FriendInTheWay( forward ) ) return;

		if ( _weapon.FirePrimary() )
		{
			_burstLeft--;
			if ( !_weapon.PrimaryAutomatic ) _rest = 0.25f;
			if ( _burstLeft <= 0 ) _rest = Game.Random.Float( Config.RestMin, Config.RestMax ) / Skill;
		}
	}

	/// <summary>
	/// Rifles are useless against armour: those who have a launcher use it, the others hold their fire.
	/// </summary>
	void ShootVehicle( Vehicle vehicle )
	{
		if ( _rocketsLeft <= 0 || _nextRocket > 0 || !vehicle.IsValid() ) return;

		var def = WeaponCatalog.Get( Type?.Launcher );
		if ( def is null ) return;

		_rocketsLeft--;
		_nextRocket = Math.Max( def.ReloadTime, 3f ) * 2f;

		// Lead a moving vehicle.
		var middle = vehicle.WorldPosition + Vector3.Up * 40f;
		var time = middle.Distance( Eye ) / Math.Max( def.ProjectileSpeed, 100f );
		middle += (vehicle.GetComponent<Rigidbody>()?.Velocity ?? Vector3.Zero) * time * 0.8f;

		var direction = (Rotation.LookAt( middle - Eye ).Angles() + _error * 0.4f).ToRotation().Forward;
		Rocket.Launch( def, Soldier, Eye + direction * 40f, direction );

		if ( !string.IsNullOrEmpty( def.AttackSound ) ) PlayLaunch( def.AttackSound );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayLaunch( string sound ) => Sound.Play( sound, WorldPosition + Vector3.Up * 60f );

	bool FriendInTheWay( Vector3 forward )
	{
		var tr = Scene.Trace.Ray( Eye, Eye + forward * 900f )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "playerclip", SoldierHealth.DeadTag )
			.Radius( 6f )
			.Run();

		return tr.Hit && tr.GameObject?.Root?.GetComponent<Soldier>() is { } hit && hit.IsOpfor == Soldier.IsOpfor;
	}
}
