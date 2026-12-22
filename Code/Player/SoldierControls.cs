namespace MilitaryRP;

/// <summary>
/// Weapon selection keys for the local player: 1-9 pick a slot (pressing the same slot again lowers
/// the weapon), 0 lowers it, mouse wheel / mouse 4-5 cycle. Switching itself is routed through the host
/// by the engine inventory.
/// </summary>
[Title( "Soldier Controls" ), Category( "Military RP" ), Icon( "keyboard" )]
public sealed class SoldierControls : Component
{
	static readonly string[] SlotActions = { "Slot1", "Slot2", "Slot3", "Slot4", "Slot5", "Slot6", "Slot7", "Slot8", "Slot9" };

	protected override void OnUpdate()
	{
		if ( IsProxy ) return;

		// A bot lives on the host's machine; the keys belong to the host's own soldier.
		if ( GetComponent<Soldier>() is { IsBot: true } ) return;

		var dead = GetComponent<SoldierHealth>() is { IsDead: true };
		var soldier = GetComponent<Soldier>();

		UpdateSpectating();
		UpdateFirstPersonTag( dead );
		UpdateStamina( soldier, dead );
		UpdateSpeed( soldier );

		var inventory = GetComponent<BaseInventoryComponent>();
		if ( !inventory.IsValid() ) return;

		if ( dead ) return;

		// Typing digits or scrolling a list in a menu shouldn't switch weapons.
		if ( GameMenus.AnyOpen ) return;

		// Inside a vehicle the weapon is put away and the digits pick seats (VehicleControls).
		if ( VehicleSeat.Of( soldier ) is { AllowWeapons: false } )
		{
			if ( inventory.ActiveItem.IsValid() && _sinceHolster > 0.3f )
			{
				_sinceHolster = 0;
				inventory.Switch( null, allowHolster: true );
			}

			return;
		}

		// Handcuffed or in the cell: hands are busy.
		if ( soldier.IsValid() && soldier.IsRestrained ) return;

		for ( int i = 0; i < SlotActions.Length; i++ )
		{
			if ( !Input.Pressed( SlotActions[i] ) ) continue;

			var item = inventory.GetSlot( i );
			if ( !item.IsValid() ) return;

			if ( inventory.ActiveItem == item )
				inventory.Switch( null, allowHolster: true );
			else
				inventory.Switch( item );

			return;
		}

		if ( Input.Pressed( "Slot0" ) )
		{
			inventory.Switch( null, allowHolster: true );
			return;
		}

		var wheel = Input.MouseWheel.y;
		if ( Input.Pressed( "SlotNext" ) || wheel < 0 ) Cycle( inventory, +1 );
		else if ( Input.Pressed( "SlotPrev" ) || wheel > 0 ) Cycle( inventory, -1 );
	}

	RealTimeSince _sinceHolster = 10;

	float _walkSpeed = -1;
	float _runSpeed;
	float _jumpSpeed;

	/// <summary>
	/// Handcuffed soldiers walk slowly; out of stamina, a soldier can't run or jump.
	/// Movement is simulated by the owner, so this runs here.
	/// </summary>
	void UpdateSpeed( Soldier soldier )
	{
		var controller = GetComponent<PlayerController>();
		if ( !controller.IsValid() || !soldier.IsValid() ) return;

		if ( _walkSpeed < 0 )
		{
			_walkSpeed = controller.WalkSpeed;
			_runSpeed = controller.RunSpeed;
			_jumpSpeed = controller.JumpSpeed;
		}

		var limit = soldier.IsCuffed ? WeaponCatalog.Combat.CuffedSpeed : float.MaxValue;

		// Aiming: slow steps, no running.
		var weapon = GetComponent<BaseInventoryComponent>()?.ActiveItem as MilitaryWeapon;
		if ( weapon is { IsAiming: true } ) limit = MathF.Min( limit, _walkSpeed * WeaponCatalog.Combat.AimWalkSpeed );

		var walk = MathF.Min( _walkSpeed, limit );
		controller.WalkSpeed = walk;
		controller.RunSpeed = Exhausted ? walk : MathF.Min( _runSpeed, limit );
		controller.JumpSpeed = CanJump ? _jumpSpeed : 0f;
	}

	// ---------- stamina (owner) ----------

	/// <summary>
	/// Current stamina of the local soldier. Spent by running and jumping, comes back while resting.
	/// </summary>
	public float Stamina { get; private set; } = -1;

	public float MaxStamina => Perks.MaxStamina( GetComponent<Soldier>() );

	/// <summary>
	/// Ran dry: no running until stamina is back to <see cref="StaminaSettings.RecoverTo"/>.
	/// </summary>
	public bool Exhausted { get; private set; }

	bool StaminaEnabled => CharacterCatalog.Config.Stamina.Max > 0;
	bool CanJump => !StaminaEnabled || Stamina >= CharacterCatalog.Config.Stamina.JumpCost;

	RealTimeSince _sinceStaminaSpent;

	void UpdateStamina( Soldier soldier, bool dead )
	{
		var settings = CharacterCatalog.Config.Stamina;
		var controller = GetComponent<PlayerController>();
		var max = MaxStamina;

		if ( !StaminaEnabled || !controller.IsValid() || dead || Stamina < 0 )
		{
			Stamina = max;
			Exhausted = false;
			return;
		}

		var delta = Time.Delta;
		var speed = controller.Velocity.WithZ( 0 ).Length;
		var busy = GameMenus.AnyOpen || VehicleSeat.Of( soldier ).IsValid();

		var running = !busy && !Exhausted && Input.Down( "Run" ) && controller.IsOnGround && speed > _walkSpeed + 15f;
		if ( running )
		{
			Stamina -= settings.RunCostPerSecond * delta;
			_sinceStaminaSpent = 0;
		}

		if ( !busy && CanJump && controller.IsOnGround && Input.Pressed( "Jump" ) )
		{
			Stamina -= settings.JumpCost;
			_sinceStaminaSpent = 0;
		}

		if ( _sinceStaminaSpent > settings.RegenDelay )
			Stamina += settings.RegenPerSecond * delta;

		Stamina = Math.Clamp( Stamina, 0f, max );

		if ( Stamina <= 0.5f ) Exhausted = true;
		else if ( Exhausted && Stamina >= Math.Min( settings.RecoverTo, max ) ) Exhausted = false;
	}

	/// <summary>
	/// Staff "spectate": the camera follows another soldier from behind while our own body stays put.
	/// </summary>
	void UpdateSpectating()
	{
		var controller = GetComponent<PlayerController>();
		if ( !controller.IsValid() ) return;

		var target = Spectator.Target;
		if ( !target.IsValid() || target.GameObject == GameObject )
		{
			if ( Spectator.Number != 0 ) Spectator.Stop();
			if ( !controller.UseCameraControls ) controller.UseCameraControls = true;
			return;
		}

		// Esc leaves spectating when no menu is open (with a menu open, Esc closes the menu first).
		if ( !GameMenus.AnyOpen && Input.EscapePressed )
		{
			Input.EscapePressed = false;
			Spectator.Stop();
			controller.UseCameraControls = true;
			return;
		}

		controller.UseCameraControls = false;

		var camera = Scene.Camera;
		if ( !camera.IsValid() ) return;

		var targetController = target.GetComponent<PlayerController>();
		var angles = targetController.IsValid() ? targetController.EyeAngles : target.WorldRotation.Angles();
		angles.pitch = Math.Clamp( angles.pitch + 10f, -60f, 70f );
		var rotation = angles.ToRotation();

		var eye = target.WorldPosition + Vector3.Up * 64f;
		var wanted = eye - rotation.Forward * 110f + Vector3.Up * 8f;

		// Don't put the camera inside a wall.
		var tr = Scene.Trace.Ray( eye, wanted )
			.Radius( 6 )
			.IgnoreGameObjectHierarchy( target.GameObject )
			.WithoutTags( "trigger", "player", GameManager.PlayerColliderTag )
			.Run();

		camera.WorldPosition = tr.Hit ? tr.EndPosition : wanted;
		camera.WorldRotation = rotation;
	}

	/// <summary>
	/// First-person arms and gun carry the "firstperson" tag. Hide them from the camera in third
	/// person (C toggles the view) and while dead; the gun in the body's hand is shown instead.
	/// </summary>
	void UpdateFirstPersonTag( bool dead )
	{
		var camera = Scene.Camera;
		var controller = GetComponent<PlayerController>();
		if ( !camera.IsValid() || !controller.IsValid() ) return;

		var hide = dead || controller.ThirdPerson || VehicleSeat.Of( GetComponent<Soldier>() ) is { AllowWeapons: false } || Spectator.Number != 0
			|| GetComponent<BaseInventoryComponent>()?.ActiveItem is MilitaryWeapon { IsScoped: true };
		if ( hide ) camera.RenderExcludeTags.Add( "firstperson" );
		else camera.RenderExcludeTags.Remove( "firstperson" );
	}

	static void Cycle( BaseInventoryComponent inventory, int direction )
	{
		var items = inventory.Items.Where( x => x.Slot >= 0 ).OrderBy( x => x.Slot ).ToList();
		if ( items.Count == 0 ) return;

		var index = items.IndexOf( inventory.ActiveItem );
		index = index < 0
			? (direction > 0 ? 0 : items.Count - 1)
			: (index + direction + items.Count) % items.Count;

		inventory.Switch( items[index] );
	}
}

/// <summary>
/// Which soldier the local staff member is watching (0 = nobody). Client only; the camera itself
/// is moved by <see cref="SoldierControls"/>.
/// </summary>
public static class Spectator
{
	public static int Number { get; private set; }

	public static Soldier Target => Number == 0 ? null : Soldier.FindByNumber( Number );

	public static void Start( int number )
	{
		var me = Soldier.Local;
		if ( me is null || !me.IsStaffEventMaster )
		{
			Notify.Local( "Наблюдение доступно администрации" );
			return;
		}

		Number = number;
		GameMenus.CloseAll();
		Notify.Local( "Наблюдение. Esc — выйти" );
	}

	public static void Stop() => Number = 0;
}
