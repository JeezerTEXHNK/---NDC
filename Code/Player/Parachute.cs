namespace MilitaryRP;

/// <summary>
/// On every player. Whoever sat in an aircraft wears a parachute until he is back on the ground:
/// Space in the air opens it, WASD steers. Also hurts people who fall without one.
/// Movement belongs to the player's own machine, so it does the flying; the host deals the damage.
/// </summary>
[Title( "Parachute" ), Category( "Military RP" ), Icon( "paragliding" )]
public sealed class Parachute : Component, PlayerController.IEvents
{
	/// <summary>
	/// Tag on damage from falling.
	/// </summary>
	public const string FallTag = "fall";

	const float SinkSpeed = 260f;
	const float GlideSpeed = 330f;
	const float MinHeight = 120f;

	[Sync] public bool IsReady { get; set; }
	[Sync] public bool IsOpen { get; set; }

	TimeSince _sinceSeat = 10;
	GameObject _canopy;

	Soldier Soldier => GetComponent<Soldier>();
	PlayerController Controller => GetComponent<PlayerController>();

	/// <summary>
	/// In the air with a closed parachute (for the hint on screen).
	/// </summary>
	public bool CanOpen => IsReady && !IsOpen && !VehicleSeat.Of( Soldier ).IsValid() && Controller is { IsOnGround: false };

	protected override void OnUpdate()
	{
		UpdateCanopy();

		if ( IsProxy || Soldier is not { IsBot: false } ) return;
		if ( CanOpen && !GameMenus.AnyOpen && Input.Pressed( "Jump" ) ) TryOpen();
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy ) return;

		var soldier = Soldier;
		var controller = Controller;
		if ( !soldier.IsValid() || !controller.IsValid() ) return;

		if ( VehicleSeat.Of( soldier ) is { } seat )
		{
			_sinceSeat = 0;
			IsOpen = false;
			IsReady = seat.Vehicle is { IsAircraft: true };
			return;
		}

		if ( soldier.GetComponent<SoldierHealth>() is { IsDead: true } )
		{
			IsOpen = false;
			IsReady = false;
			return;
		}

		// Back on the ground. Not right after getting out: the controller may still remember standing.
		if ( controller.IsOnGround )
		{
			if ( _sinceSeat > 0.5f )
			{
				IsOpen = false;
				IsReady = false;
			}

			return;
		}

		if ( IsOpen ) Glide( soldier, controller );
	}

	void TryOpen()
	{
		var below = Scene.Trace.Ray( WorldPosition + Vector3.Up * 10f, WorldPosition + Vector3.Down * MinHeight )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "playerclip" )
			.Run();

		if ( !below.Hit ) IsOpen = true;
	}

	void Glide( Soldier soldier, PlayerController controller )
	{
		var body = controller.Body;
		if ( !body.IsValid() ) return;

		var move = soldier.IsBot || GameMenus.AnyOpen ? Vector3.Zero : Input.AnalogMove;
		var wanted = Rotation.FromYaw( controller.EyeAngles.yaw ) * new Vector3( move.x, move.y, 0f ).ClampLength( 1f ) * GlideSpeed;

		var velocity = body.Velocity;
		var across = velocity.WithZ( 0f );
		across += (wanted - across).ClampLength( 350f * Time.Delta );

		// Brakes hard from free fall, but not at once.
		var fall = velocity.z;
		if ( fall < -SinkSpeed ) fall = MathF.Min( fall + 2600f * Time.Delta, -SinkSpeed );

		body.Velocity = across.WithZ( fall );
	}

	// ---------- landing ----------

	void PlayerController.IEvents.OnLanded( float distance, Vector3 impactVelocity )
	{
		if ( IsProxy || VehicleSeat.Of( Soldier ).IsValid() ) return;

		var speed = -impactVelocity.z;
		if ( speed > CharacterCatalog.Config.Fall.SafeSpeed ) ReportFall( speed );
	}

	[Rpc.Host]
	void ReportFall( float speed )
	{
		var owner = Network.Owner ?? Connection.Host;
		if ( Rpc.Caller != owner || !float.IsFinite( speed ) ) return;

		var fall = CharacterCatalog.Config.Fall;
		var damage = (Math.Min( speed, 6000f ) - fall.SafeSpeed) * fall.DamagePerSpeed;
		if ( damage <= 0f || GetComponent<SoldierHealth>() is not { } health ) return;

		var info = new DamageInfo { Damage = damage, Position = WorldPosition };
		info.Tags.Add( FallTag );
		((IDamageable)health).OnDamage( info );
	}

	// ---------- what everyone sees ----------

	void UpdateCanopy()
	{
		if ( Application.IsDedicatedServer ) return;

		if ( !IsOpen )
		{
			if ( _canopy.IsValid() ) _canopy.Destroy();
			_canopy = null;
			return;
		}

		if ( !_canopy.IsValid() ) _canopy = CreateCanopy();
		_canopy.WorldRotation = Rotation.FromYaw( WorldRotation.Yaw() );
	}

	GameObject CreateCanopy()
	{
		var root = new GameObject( GameObject, true, "Parachute" );
		root.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		root.NetworkMode = NetworkMode.Never;

		AddPart( root, "models/dev/sphere.vmdl", new Vector3( 0, 0, 235 ), new Vector3( 210, 210, 70 ), Rotation.Identity, new Color( 0.33f, 0.37f, 0.24f ) );

		// Four lines from the shoulders to the edge.
		var shoulders = new Vector3( 0, 0, 58 );
		for ( var i = 0; i < 4; i++ )
		{
			var edge = Rotation.FromYaw( 45f + 90f * i ) * new Vector3( 96, 0, 0 ) + Vector3.Up * 225f;
			var line = edge - shoulders;
			AddPart( root, "models/dev/box.vmdl", shoulders + line * 0.5f, new Vector3( line.Length, 1f, 1f ), Rotation.LookAt( line ), new Color( 0.1f, 0.1f, 0.09f ) );
		}

		return root;
	}

	static void AddPart( GameObject parent, string path, Vector3 position, Vector3 size, Rotation rotation, Color tint )
	{
		var model = Model.Load( path );
		var bounds = model?.Bounds.Size ?? Vector3.Zero;
		if ( bounds.x <= 0f || bounds.y <= 0f || bounds.z <= 0f ) return;

		var go = new GameObject( parent, true, "Part" );
		go.LocalPosition = position;
		go.LocalRotation = rotation;
		go.LocalScale = new Vector3( size.x / bounds.x, size.y / bounds.y, size.z / bounds.z );

		var renderer = go.AddComponent<ModelRenderer>();
		renderer.Model = model;
		renderer.Tint = tint;
	}

	protected override void OnDisabled()
	{
		if ( _canopy.IsValid() ) _canopy.Destroy();
		_canopy = null;
	}
}
