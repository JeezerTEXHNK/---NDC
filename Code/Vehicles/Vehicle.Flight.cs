namespace MilitaryRP;

/// <summary>
/// Helicopters. Arcade flight: the pilot asks for a speed, a turn and a climb, and the machine leans into it
/// by itself. With no keys pressed it hovers. On the ground it stands on its wheels like any other vehicle.
/// </summary>
public sealed partial class Vehicle
{
	/// <summary>
	/// The rotor lifts from this share of full speed on.
	/// </summary>
	const float RotorLiftStart = 0.5f;
	const float RotorLiftFull = 0.9f;

	public bool IsAircraft => Definition is { Aircraft: true };

	/// <summary>
	/// 0 = stopped, 1 = full speed. Every machine works it out by itself from <see cref="EngineOn"/>.
	/// </summary>
	public float RotorSpeed { get; private set; }

	/// <summary>
	/// How far below the wheels the ground is, units.
	/// </summary>
	public float HeightAboveGround { get; private set; }
	public int HeightMeters => (int)MathF.Round( HeightAboveGround * 0.0254f );

	float Lift => Math.Clamp( (RotorSpeed - RotorLiftStart) / (RotorLiftFull - RotorLiftStart), 0f, 1f );

	TimeSince _sinceHeight = 10;

	/// <summary>
	/// Every machine, every frame.
	/// </summary>
	void UpdateRotor()
	{
		if ( Definition is not { Aircraft: true } def ) return;

		// The engine spins it up in a few seconds; without one it keeps some lift for a moment (autorotation).
		var spinUp = 1f / MathF.Max( def.SpoolTime, 0.5f );
		RotorSpeed = IsWrecked
			? 0f
			: Math.Clamp( RotorSpeed + (EngineOn ? spinUp : -0.07f) * Time.Delta, 0f, 1f );

		if ( _sinceHeight < 0.1f ) return;
		_sinceHeight = 0;

		const float reach = 20000f;
		var start = WorldPosition + Vector3.Up * 10f;
		var tr = Scene.Trace.Ray( start, start + Vector3.Down * reach )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "playerclip", "player", GameManager.PlayerColliderTag, SoldierHealth.DeadTag )
			.Run();

		HeightAboveGround = MathF.Max( (tr.Hit ? tr.Distance : reach) - 10f, 0f );
	}

	/// <summary>
	/// Host: one tick of flying. <paramref name="controls"/> is null with nobody at the controls.
	/// </summary>
	void SimulateFlight( VehicleDefinition def, VehicleControls controls )
	{
		var body = Body;
		if ( !body.IsValid() ) return;

		var dt = Time.Delta;
		var gravity = MathF.Max( Scene.PhysicsWorld.Gravity.Length, 1f );
		var (grounded, normal) = SimulateSprings( def, body, gravity, dt );

		var flying = controls.IsValid();
		var climb = flying ? Math.Clamp( controls.Climb, -1f, 1f ) : 0f;
		var lift = WorldRotation.Up.z > 0.2f ? Lift : 0f;

		// On its wheels it stays there until the pilot pulls up.
		if ( grounded > 0f && (climb <= 0f || lift <= 0f) )
		{
			SimulateRoll( def, null, grounded, normal );
			return;
		}

		// No lift: it falls like a stone.
		if ( lift <= 0f ) return;

		var throttle = flying ? Math.Clamp( controls.Drive.x, -1f, 1f ) : 0f;
		var steer = flying ? Math.Clamp( controls.Drive.y, -1f, 1f ) : 0f;

		var facing = Rotation.FromYaw( WorldRotation.Yaw() );
		var forward = facing.Forward;
		var left = facing.Left;

		var velocity = body.Velocity;
		var speed = velocity.Dot( forward );
		var slide = velocity.Dot( left );

		// ---------- speed ----------

		var maxForward = MathF.Max( def.MaxSpeed * VehicleCatalog.KmhToUnits * (Has( VehicleModules.Engine ) ? 0.5f : 1f), 1f );
		var target = throttle >= 0f ? throttle * maxForward : throttle * def.MaxReverse * VehicleCatalog.KmhToUnits;

		var step = def.Acceleration * (MathF.Abs( throttle ) < 0.05f ? 0.6f : 1f) * lift * dt;
		var alongChange = Math.Clamp( target - speed, -step, step );

		var acrossStep = def.Acceleration * 0.8f * lift * dt;
		var acrossChange = Math.Clamp( -slide, -acrossStep, acrossStep );

		// ---------- height ----------

		var rise = climb * def.ClimbSpeed;

		// A dead engine only slows the fall; a damaged one can't hold the height but still lands softly.
		if ( !EngineOn ) rise = -300f;
		else if ( Has( VehicleModules.Engine ) ) rise = climb < 0f ? rise : -80f;

		if ( rise > 0f && WorldPosition.z > def.MaxAltitude ) rise = 0f;

		// The air cushion under the rotor: the last metres down are slow.
		if ( EngineOn && rise < 0f && HeightAboveGround < 260f )
			rise = MathF.Max( rise, -(60f + HeightAboveGround * 0.8f) );

		var riseStep = 550f * lift * dt;
		var riseChange = Math.Clamp( rise - velocity.z, -riseStep, riseStep );

		body.Velocity += forward * alongChange + left * acrossChange + Vector3.Up * (gravity * lift * dt + riseChange);

		// ---------- leaning and turning ----------

		var speed01 = Math.Clamp( speed / maxForward, -1f, 1f );
		var nose = MathF.Tan( ((speed01 * 0.4f + throttle * 0.6f) * def.TiltAngle).DegreeToRadian() );
		var bank = MathF.Tan( (steer * MathF.Abs( speed01 ) * def.TiltAngle * 1.3f).DegreeToRadian() );
		var up = (Vector3.Up + forward * nose + left * bank).Normal;

		var turn = steer * def.TurnRate.DegreeToRadian() * (1f - 0.35f * MathF.Abs( speed01 ));

		// Without the tail rotor it spins; speed holds it straighter.
		if ( Has( VehicleModules.Running ) ) turn = 2.4f * (1f - 0.6f * MathF.Abs( speed01 )) + turn * 0.3f;
		if ( !EngineOn ) turn *= 0.4f;

		var wanted = WorldRotation.Up.Cross( up ) * 4f + Vector3.Up * turn;
		body.AngularVelocity += (wanted - body.AngularVelocity).ClampLength( 5f * lift * dt );
	}
}
