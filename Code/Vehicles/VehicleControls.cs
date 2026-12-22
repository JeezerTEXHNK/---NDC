namespace MilitaryRP;

/// <summary>
/// On every player: while he sits in a vehicle, sends his driving and aiming to the host (which simulates
/// the vehicle), switches seats and puts the camera behind the vehicle.
/// </summary>
[Title( "Vehicle Controls" ), Category( "Military RP" ), Icon( "sports_esports" )]
public sealed class VehicleControls : Component, ICameraModifier
{
	/// <summary>
	/// x = forward, y = left, -1..1.
	/// </summary>
	[Sync] public Vector2 Drive { get; set; }
	[Sync] public bool Brake { get; set; }

	/// <summary>
	/// Helicopters: 1 = up, -1 = down.
	/// </summary>
	[Sync] public float Climb { get; set; }
	[Sync] public bool Horn { get; set; }
	[Sync] public bool Fire { get; set; }

	/// <summary>
	/// The point under the gunner's crosshair.
	/// </summary>
	[Sync] public Vector3 AimPoint { get; set; }

	static readonly string[] SeatActions = { "Slot1", "Slot2", "Slot3", "Slot4", "Slot5", "Slot6", "Slot7", "Slot8" };

	RealTimeSince _sinceFire = 10;
	float _blocked;

	public Soldier Soldier => GetComponent<Soldier>();
	public VehicleSeat Seat => VehicleSeat.Of( Soldier );

	bool IsLocalPlayer => !IsProxy && Soldier is { IsBot: false };

	/// <summary>
	/// Every machine: whoever sits has no body of his own to walk with, and the engine's walking code
	/// fails every tick when it looks for one. So it's off until he gets out. The seat also switches his
	/// body and colliders off and doesn't switch them back on, which would leave him unable to walk.
	/// </summary>
	protected override void OnFixedUpdate()
	{
		var walk = GetComponent<Sandbox.Movement.MoveModeWalk>( true );
		if ( !walk.IsValid() ) return;

		var onFoot = !GetComponentInParent<VehicleSeat>().IsValid();

		if ( onFoot && GetComponent<PlayerController>() is { } controller )
		{
			if ( controller.Body.IsValid() && !controller.Body.Enabled ) controller.Body.Enabled = true;
			if ( controller.ColliderObject.IsValid() && !controller.ColliderObject.Enabled ) controller.ColliderObject.Enabled = true;
		}

		if ( walk.Enabled != onFoot ) walk.Enabled = onFoot;
	}

	protected override void OnUpdate()
	{
		if ( !IsLocalPlayer ) return;

		var seat = Seat;
		var vehicle = seat.IsValid() ? seat.Vehicle : null;

		if ( !vehicle.IsValid() || GameMenus.AnyOpen )
		{
			Drive = Vector2.Zero;
			Brake = false;
			Climb = 0f;
			Horn = false;
			Fire = false;
			return;
		}

		if ( seat.IsDriver )
		{
			var move = Input.AnalogMove;
			Drive = new Vector2( Math.Clamp( move.x, -1f, 1f ), Math.Clamp( move.y, -1f, 1f ) );
			var aircraft = vehicle.IsAircraft;
			Brake = !aircraft && Input.Down( "Jump" );
			Climb = !aircraft ? 0f : (Input.Down( "Jump" ) ? 1f : 0f) - (Input.Down( "Duck" ) ? 1f : 0f);

			// The left button: rockets if there are any, otherwise the horn.
			var rockets = vehicle.Definition?.Rockets is not null;
			if ( rockets && Input.Down( "attack1" ) ) _sinceFire = 0;
			Fire = rockets && _sinceFire < 0.15f;
			Horn = !rockets && !aircraft && Input.Down( "attack1" );

			if ( Input.Pressed( "Reload" ) ) vehicle.RequestFlip();
		}
		else
		{
			Drive = Vector2.Zero;
			Brake = false;
			Climb = 0f;
			Horn = false;

			// Held a moment longer, so a quick click isn't lost between two network updates.
			if ( seat.IsGunner && Input.Down( "attack1" ) ) _sinceFire = 0;
			Fire = seat.IsGunner && _sinceFire < 0.15f;
		}

		// In an open seat the digits pick weapons as usual.
		if ( seat.AllowWeapons ) return;

		for ( var i = 0; i < SeatActions.Length; i++ )
		{
			if ( Input.Pressed( SeatActions[i] ) ) vehicle.RequestSeat( i );
		}
	}

	int ICameraModifier.CameraOrder => 100;

	/// <summary>
	/// The camera flies behind the vehicle and turns with it; the mouse looks around.
	/// Open seats keep the normal camera, so people can shoot from them.
	/// </summary>
	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( Scene.Camera != camera || !IsLocalPlayer || Spectator.Number != 0 ) return;

		var seat = Seat;
		var vehicle = seat.IsValid() ? seat.Vehicle : null;
		var controller = GetComponent<PlayerController>();
		if ( !vehicle.IsValid() || seat.AllowWeapons || !controller.IsValid() )
		{
			_blocked = 0;
			return;
		}

		var def = vehicle.Definition;
		var distance = def?.CameraDistance ?? 280f;
		var height = def?.CameraHeight ?? 90f;

		var eyes = controller.EyeAngles;
		var rotation = Rotation.From( Math.Clamp( eyes.pitch + 8f, -50f, 75f ), vehicle.WorldRotation.Yaw() + eyes.yaw, 0f );
		var pivot = vehicle.WorldPosition + Vector3.Up * height;
		var wanted = pivot + rotation.Backward * distance;

		var tr = Scene.Trace.Ray( pivot, wanted )
			.Radius( 8f )
			.IgnoreGameObjectHierarchy( vehicle.GameObject )
			.WithoutTags( "trigger", "player", GameManager.PlayerColliderTag, SoldierHealth.DeadTag )
			.Run();

		// In at once when something is in the way, back out smoothly.
		var clear = tr.Hit ? tr.Distance : distance;
		_blocked = _blocked <= 0 || clear < _blocked ? clear : MathX.Lerp( _blocked, clear, Math.Clamp( Time.Delta * 4f, 0f, 1f ) );

		view.Position = pivot + rotation.Backward * _blocked;
		view.Rotation = rotation;

		if ( seat.IsGunner || (seat.IsDriver && def?.Rockets is not null) ) UpdateAim( vehicle, view.Position, rotation.Forward );
	}

	void UpdateAim( Vehicle vehicle, Vector3 from, Vector3 forward )
	{
		var end = from + forward * 20000f;
		var tr = Scene.Trace.Ray( from, end )
			.IgnoreGameObjectHierarchy( vehicle.GameObject )
			.WithoutTags( "trigger", "playerclip", SoldierHealth.DeadTag )
			.Run();

		AimPoint = tr.Hit ? tr.EndPosition : end;
	}
}
