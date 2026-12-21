namespace MilitaryRP;

public sealed partial class Vehicle
{
	/// <summary>
	/// How fast the suspension answers, radians per second, and how much of the bouncing it swallows (1 = all).
	/// </summary>
	const float SpringRate = 13f;
	const float SpringDamping = 0.55f;

	/// <summary>
	/// Wheel rays start this far above the ground line of the model (its z = 0).
	/// </summary>
	const float RayHeight = 40f;

	/// <summary>
	/// Host: one tick of driving. <paramref name="controls"/> is null with nobody at the wheel: the vehicle brakes.
	/// </summary>
	void SimulateDrive( VehicleDefinition def, VehicleControls controls )
	{
		var body = Body;
		if ( !body.IsValid() ) return;

		var dt = Time.Delta;
		var gravity = Scene.PhysicsWorld.Gravity;
		var gravityLength = MathF.Max( gravity.Length, 1f );

		var (grounded, normal) = SimulateSprings( def, body, gravityLength, dt );
		if ( grounded > 0f ) SimulateRoll( def, controls, grounded, normal );
	}

	/// <summary>
	/// Host: rolling on the wheels or tracks: engine, brakes, grip, turning.
	/// </summary>
	void SimulateRoll( VehicleDefinition def, VehicleControls controls, float grounded, Vector3 normal )
	{
		var body = Body;
		var dt = Time.Delta;
		var gravity = Scene.PhysicsWorld.Gravity;
		var gravityLength = MathF.Max( gravity.Length, 1f );

		// Directions along the ground.
		var forward = (WorldRotation.Forward - normal * WorldRotation.Forward.Dot( normal )).Normal;
		var left = normal.Cross( forward ).Normal;

		var throttle = 0f;
		var steer = 0f;
		var brake = true;

		if ( controls.IsValid() )
		{
			throttle = Math.Clamp( controls.Drive.x, -1f, 1f );
			steer = Math.Clamp( controls.Drive.y, -1f, 1f );
			brake = controls.Brake;
		}

		if ( !EngineOn || Has( VehicleModules.Running ) ) throttle = 0f;

		var power = Has( VehicleModules.Engine ) ? 0.45f : 1f;
		var velocity = body.Velocity;
		var speed = velocity.Dot( forward );
		var slide = velocity.Dot( left );

		// ---------- along ----------

		var maxForward = def.MaxSpeed * VehicleCatalog.KmhToUnits * power;
		var maxReverse = def.MaxReverse * VehicleCatalog.KmhToUnits * power;
		var target = throttle >= 0 ? throttle * maxForward : throttle * maxReverse;

		// Gravity pulls along the slope during this tick; the engine and the brakes work against that too.
		var slope = gravity.Dot( forward );
		var assist = MathF.Min( MathF.Abs( slope ), gravityLength * 0.6f );

		float rate;
		if ( brake )
		{
			target = 0f;
			rate = def.Braking + assist;
		}
		else if ( MathF.Abs( throttle ) < 0.05f )
		{
			// Rolls on, slowly losing speed; stands still once it has nearly stopped.
			target = 0f;
			rate = MathF.Abs( speed ) < 40f ? def.Braking + assist : 110f;
		}
		else if ( MathF.Abs( speed ) > 30f && MathF.Sign( speed ) != MathF.Sign( target ) )
		{
			rate = def.Braking + assist;
		}
		else
		{
			// Pulls less the closer it gets to top speed.
			var limit = throttle >= 0 ? maxForward : maxReverse;
			var left01 = 1f - Math.Clamp( MathF.Abs( speed ) / MathF.Max( limit, 1f ), 0f, 1f );
			rate = def.Acceleration * power * (0.35f + 0.65f * left01) + assist;
		}

		var step = rate * grounded * dt;
		var alongChange = Math.Clamp( target - (speed + slope * dt), -step, step );

		// ---------- across ----------

		var acrossStep = def.Grip * (brake && controls.IsValid() ? 0.6f : 1f) * grounded * dt;
		var acrossChange = Math.Clamp( -(slide + gravity.Dot( left ) * dt), -acrossStep, acrossStep );

		body.Velocity += forward * alongChange + left * acrossChange;

		// ---------- turning ----------

		var up = WorldRotation.Up;
		var turn = body.AngularVelocity.Dot( up );
		var wanted = 0f;

		if ( def.Tracked )
		{
			if ( EngineOn && !Has( VehicleModules.Running ) )
				wanted = steer * def.TurnRate.DegreeToRadian() * power * (1f - 0.45f * Math.Clamp( MathF.Abs( speed ) / MathF.Max( maxForward, 1f ), 0f, 1f ));
		}
		else
		{
			// A bicycle: the turn follows from the speed and the angle of the front wheels...
			var wheelbase = MathF.Max( def.WheelX[0] - def.WheelX[^1], 30f );
			var angle = steer * def.SteerAngle.DegreeToRadian() / (1f + MathF.Abs( speed ) / 900f);
			wanted = speed * MathF.Tan( angle ) / wheelbase;

			// ...but never sharper than the tyres hold.
			var limit = def.Grip * 0.9f / MathF.Max( MathF.Abs( speed ), 60f );
			wanted = Math.Clamp( wanted, -limit, limit );
		}

		var turnStep = 6f * grounded * dt;
		body.AngularVelocity += up * Math.Clamp( wanted - turn, -turnStep, turnStep );
	}

	/// <summary>
	/// Holds the body up on its wheels. Returns the share of wheels on the ground and the ground's normal.
	/// </summary>
	(float Grounded, Vector3 Normal) SimulateSprings( VehicleDefinition def, Rigidbody body, float gravity, float dt )
	{
		var count = def.WheelX.Count * 2;
		var share = body.Mass / count;
		var down = WorldRotation.Down;

		// At rest the springs are squeezed exactly enough to carry the weight with the model's z = 0 on the ground.
		var sag = gravity / (SpringRate * SpringRate);
		var length = RayHeight + sag;

		var hits = 0;
		var normal = Vector3.Zero;

		for ( var axle = 0; axle < def.WheelX.Count; axle++ )
		{
			var x = def.WheelX[axle];
			var bottom = axle < def.WheelZ.Count ? def.WheelZ[axle] : 0f;

			for ( var side = -1; side <= 1; side += 2 )
			{
				var top = WorldTransform.PointToWorld( new Vector3( x, def.WheelY * side, bottom + RayHeight ) );

				var tr = Scene.Trace.Ray( top, top + down * length )
					.IgnoreGameObjectHierarchy( GameObject )
					.WithoutTags( "trigger", "playerclip", "player", GameManager.PlayerColliderTag, SoldierHealth.DeadTag )
					.Run();

				// Too steep to stand on: a wall, or the vehicle lies on its side.
				if ( !tr.Hit || tr.StartedSolid || tr.Normal.z < 0.5f || tr.Normal.Dot( down ) > -0.5f ) continue;

				hits++;
				normal += tr.Normal;

				var squeeze = length - tr.Distance;
				var rising = body.GetVelocityAtPoint( top ).Dot( tr.Normal );
				var push = SpringRate * SpringRate * squeeze - 2f * SpringDamping * SpringRate * rising;
				push = Math.Clamp( push, 0f, gravity * 5f );

				body.ApplyImpulseAt( top, tr.Normal * (push * share * dt) );
			}
		}

		return hits == 0 ? (0f, Vector3.Up) : ((float)hits / count, normal.Normal);
	}

	// ---------- hitting things ----------

	TimeSince _sinceImpact = 10;

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || IsWrecked || Definition is not { } def || _sinceImpact < 0.5f ) return;
		if ( collision.Other.GameObject?.Root?.GetComponent<Soldier>() is not null ) return;

		var hit = MathF.Abs( collision.Contact.NormalSpeed );
		if ( hit < 180f ) return;

		_sinceImpact = 0;
		ImpactSound( Math.Clamp( hit / 700f, 0.25f, 1f ) );

		// Up to about 35 km/h only the paint suffers.
		if ( hit < 380f ) return;
		Hurt( (hit - 380f) * def.CrashDamage * (def.Tracked ? 0.4f : 1f), null, "авария" );
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	void ImpactSound( float volume )
	{
		if ( Application.IsDedicatedServer ) return;

		var sound = Sound.Play( "sounds/vehicles/mrp_impact.sound", WorldPosition );
		if ( sound is not null ) sound.Volume *= volume;
	}
}
