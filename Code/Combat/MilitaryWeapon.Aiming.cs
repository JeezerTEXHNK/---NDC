namespace MilitaryRP;

/// <summary>
/// Aiming down the sights (ПКМ), optical scopes and recoil. All of it lives on the owning client:
/// he simulates his own shots, the host only checks what they hit.
/// </summary>
public sealed partial class MilitaryWeapon
{
	/// <summary>
	/// Owning client: ПКМ is held with a firearm in hand.
	/// </summary>
	public bool IsAiming { get; private set; }

	/// <summary>
	/// 0 = from the hip, 1 = fully aimed.
	/// </summary>
	public float AimAmount { get; private set; }

	/// <summary>
	/// Looking through an optical scope: the HUD draws the reticle and the gun itself is hidden.
	/// </summary>
	public bool IsScoped => AimAmount > 0.9f && (Definition?.Scope ?? false);

	/// <summary>
	/// "6" for the ×6 label under the scope.
	/// </summary>
	public float AimZoom => Math.Max( Definition?.AimZoom ?? 1f, 1f );

	float _recoilPitch;
	float _recoilYaw;
	float _viewKick;
	float _baseSensitivity = -1;

	void UpdateAiming()
	{
		var def = Definition;
		var holder = HolderSoldier;
		if ( def is null || !holder.IsValid() || holder.IsBot ) return;

		IsAiming = !IsEquipment
			&& def.AimZoom > 1f
			&& Input.Down( "attack2" )
			&& !GameMenus.AnyOpen
			&& !IsReloading
			&& !IsInsideVehicle
			&& HolderHealth is not { IsDead: true }
			&& !holder.IsRestrained;

		var time = Math.Max( def.AimTime, 0.02f ) / (1f + Perks.Value( holder, "aim" ) / 100f);
		AimAmount = MathX.Approach( AimAmount, IsAiming ? 1f : 0f, Time.Delta / time );

		if ( !IsEquipment )
			SpreadScale = MathX.Lerp( 1f, Math.Clamp( def.AimSpread, 0f, 1f ), AimAmount );

		UpdateSensitivity();
		ApplyRecoil();
		_viewKick = MathX.Approach( _viewKick, 0f, Time.Delta * 12f );
	}

	/// <summary>
	/// The mouse slows down with the zoom, or a scope would be impossible to hold on a target.
	/// </summary>
	void UpdateSensitivity()
	{
		var controller = Owner;
		if ( !controller.IsValid() ) return;

		if ( _baseSensitivity < 0 )
		{
			if ( AimAmount <= 0 ) return;
			_baseSensitivity = controller.LookSensitivity;
		}

		controller.LookSensitivity = _baseSensitivity / MathX.Lerp( 1f, AimZoom, AimAmount );
		if ( AimAmount <= 0 ) _baseSensitivity = -1;
	}

	void StopAiming()
	{
		IsAiming = false;
		AimAmount = 0;
		_recoilPitch = 0;
		_recoilYaw = 0;
		_viewKick = 0;

		if ( _baseSensitivity >= 0 && Owner.IsValid() ) Owner.LookSensitivity = _baseSensitivity;
		_baseSensitivity = -1;
	}

	/// <summary>
	/// Every machine shows the shot; the host also lets the NPC soldiers around hear it.
	/// </summary>
	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		if ( Networking.IsHost ) NpcSoldier.HearShot( HolderSoldier );
	}

	// ---------- recoil ----------

	/// <summary>
	/// Called for every shot of a player. Aiming and crouching steady the weapon.
	/// </summary>
	void AddRecoil()
	{
		var def = Definition;
		var holder = HolderSoldier;
		if ( def is null || def.Recoil <= 0 || !holder.IsValid() || holder.IsBot || IsProxy ) return;

		var kick = def.Recoil * (1f - Math.Clamp( Perks.Value( holder, "recoil" ) / 100f, 0f, 0.9f ));
		kick *= MathX.Lerp( 1f, 0.75f, AimAmount );
		if ( Owner is { IsDucking: true } ) kick *= 0.75f;

		_recoilPitch += kick;
		_recoilYaw += kick * Game.Random.Float( -0.45f, 0.45f );
		_viewKick = Math.Min( _viewKick + 1f, 2f );
	}

	/// <summary>
	/// Spread the kick over a few frames, so the view climbs instead of jumping.
	/// </summary>
	void ApplyRecoil()
	{
		if ( MathF.Abs( _recoilPitch ) < 0.001f && MathF.Abs( _recoilYaw ) < 0.001f ) return;

		var controller = Owner;
		if ( !controller.IsValid() ) return;

		var share = Math.Clamp( Time.Delta * 22f, 0f, 1f );
		var pitch = _recoilPitch * share;
		var yaw = _recoilYaw * share;
		_recoilPitch -= pitch;
		_recoilYaw -= yaw;

		var angles = controller.EyeAngles;
		angles.pitch = Math.Clamp( angles.pitch - pitch, -89f, 89f );
		angles.yaw += yaw;
		controller.EyeAngles = angles;
	}

	// ---------- camera and first-person model ----------

	void AimCamera( ref CameraView view )
	{
		if ( AimAmount <= 0 ) return;

		var zoom = MathX.Lerp( 1f, AimZoom, AimAmount );
		var half = MathX.DegreeToRadian( view.FieldOfView * 0.5f );
		view.FieldOfView = MathX.RadianToDegree( MathF.Atan( MathF.Tan( half ) / zoom ) ) * 2f;

		// A scope is always looked through with the eye, also in third person.
		if ( IsScoped && Owner is { ThirdPerson: true } controller )
			view.Position = controller.EyePosition + view.Rotation.Forward * 8f;
	}

	protected override void PlaceViewModel( CameraComponent camera, in CameraView view )
	{
		base.PlaceViewModel( camera, in view );
		if ( !ViewModel.IsValid() || IsEquipment ) return;

		// Aimed: the gun moves to the middle of the view, close under the line of sight.
		var aimed = new Vector3( FirstPersonOffset.x - 3f, 0f, AimHeight( Definition ) );
		var offset = (aimed - FirstPersonOffset) * AimAmount;
		offset.x -= _viewKick * 0.9f;

		ViewModel.WorldPosition += view.Rotation * offset;
	}

	float _sightHeight;

	/// <summary>
	/// The sights are at the very top of the gun: bring that edge just under the middle of the screen.
	/// </summary>
	float AimHeight( WeaponDefinition def )
	{
		if ( def is { AimHeight: not 0 } ) return def.AimHeight;
		return -_sightHeight - 0.15f;
	}

	void MeasureSights( GameObject gun )
	{
		_sightHeight = 5f;

		var renderer = gun.GetComponentInChildren<BaseWeaponModel>( true )?.Renderer;
		if ( !renderer.IsValid() || renderer.Model is null ) return;

		var local = gun.WorldTransform.ToLocal( renderer.WorldTransform );
		_sightHeight = renderer.Model.Bounds.Transform( local ).Maxs.z;
	}
}
