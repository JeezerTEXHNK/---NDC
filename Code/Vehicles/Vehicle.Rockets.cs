namespace MilitaryRP;

/// <summary>
/// Weapons besides the turning gun: the pilot's rockets, and the hitscan shots of automatic cannons.
/// </summary>
public sealed partial class Vehicle
{
	const string TracerPrefab = "prefabs/effects/default_tracer.prefab";

	/// <summary>
	/// Where rockets leave from, in turns.
	/// </summary>
	[Property] public List<GameObject> RocketPods { get; set; } = new();

	[Sync( SyncFlags.FromHost )] public int Rockets { get; set; }

	TimeSince _sinceRocket = 100;
	int _nextPod;

	/// <summary>
	/// Host: the driver fires rockets towards his crosshair, as far to the side as the pods allow.
	/// </summary>
	void TickRockets( VehicleGunDefinition rockets, Soldier driver, VehicleControls controls )
	{
		if ( !controls.IsValid() || !controls.Fire || Rockets <= 0 ) return;
		if ( _sinceRocket < rockets.Delay || Has( VehicleModules.Gun ) || !controls.AimPoint.IsFinite ) return;

		var pods = RocketPods?.Where( x => x.IsValid() ).ToList();
		if ( pods is not { Count: > 0 } ) return;

		_sinceRocket = 0;
		Rockets--;

		var pod = pods[_nextPod++ % pods.Count];

		// Close targets would make the two pods cross their fire: aim no nearer than this.
		var local = WorldTransform.PointToLocal( controls.AimPoint ) - pod.LocalPosition;
		if ( local.x < 400f ) local = local.WithX( 400f );

		var angles = Rotation.LookAt( local ).Angles();
		var yaw = Math.Clamp( MathX.DeltaDegrees( 0f, angles.yaw ), -rockets.MaxYaw, rockets.MaxYaw );
		var pitch = Math.Clamp( MathX.DeltaDegrees( 0f, angles.pitch ), rockets.MinPitch, rockets.MaxPitch );
		var direction = (WorldRotation * Rotation.From( pitch, yaw, 0f )).Forward;

		Rocket.Launch( rockets.Projectile, driver, pod.WorldPosition, direction,
			rockets.Speed, rockets.Damage, rockets.BlastRadius, $"{Title}, {rockets.Name.ToLower()}", GameObject );
		RocketSound( pod.WorldPosition );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void RocketSound( Vector3 position )
	{
		var sound = Definition?.Rockets?.Sound;
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( sound ) ) return;
		Sound.Play( sound, position );
	}

	/// <summary>
	/// Host: one shell of an automatic cannon. It lands at once and has a small burst.
	/// </summary>
	void FireShell( VehicleGunDefinition gun, Soldier gunner, Vector3 from, Vector3 direction )
	{
		var spread = Rotation.LookAt( direction )
			* Rotation.From( Random.Shared.Float( -gun.Spread, gun.Spread ), Random.Shared.Float( -gun.Spread, gun.Spread ), 0f );
		var end = from + spread.Forward * gun.Range;

		var tr = Scene.Trace.Ray( from, end )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "playerclip", SoldierHealth.DeadTag )
			.Run();

		ShellEffects( from, tr.Hit ? tr.EndPosition : end );
		if ( !tr.Hit ) return;

		var hit = tr.EndPosition;

		// Whatever was hit directly, people aside: they are counted by the burst below.
		if ( tr.GameObject?.GetComponentInParent<IDamageable>() is { } target and not SoldierHealth )
			target.OnDamage( ShellDamage( gun.Damage, gunner, hit ) );

		foreach ( var soldier in Soldier.All.ToArray() )
		{
			if ( VehicleSeat.Of( soldier ).IsValid() ) continue;

			var distance = (soldier.WorldPosition + Vector3.Up * 36f).Distance( hit ) - 30f;
			if ( distance > gun.BlastRadius || soldier.GetComponent<SoldierHealth>() is not { IsDead: false } health ) continue;

			var share = 1f - 0.7f * Math.Clamp( distance / MathF.Max( gun.BlastRadius, 1f ), 0f, 1f );
			((IDamageable)health).OnDamage( ShellDamage( gun.Damage * share, gunner, hit ) );
		}
	}

	DamageInfo ShellDamage( float damage, Soldier gunner, Vector3 position )
	{
		var info = new DamageInfo
		{
			Damage = damage,
			Attacker = gunner.IsValid() ? gunner.GameObject : null,
			Weapon = GameObject,
			Position = position,
		};
		info.Tags.Add( Explosives.DamageTag );
		return info;
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	void ShellEffects( Vector3 from, Vector3 to )
	{
		if ( Application.IsDedicatedServer ) return;

		var sound = Definition?.Gun?.Sound;
		if ( !string.IsNullOrEmpty( sound ) ) Sound.Play( sound, from );

		var direction = (to - from).Normal;

		if ( GameObject.GetPrefab( TracerPrefab ) is not null )
		{
			var tracer = GameObject.Clone( TracerPrefab, new CloneConfig { Transform = new Transform( from, Rotation.LookAt( direction ) ), StartEnabled = true } );
			tracer?.GetComponentInChildren<ITargetedEffect>()?.SetTarget( to );
		}

		var tr = Scene.Trace.Ray( to - direction * 20f, to + direction * 20f )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "playerclip" )
			.Run();
		if ( tr.Hit ) BaseCombatWeapon.ImpactEffect( tr );
	}
}
