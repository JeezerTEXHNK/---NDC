namespace MilitaryRP;

public sealed partial class Vehicle
{
	/// <summary>
	/// Shells ready to fire, and in total (ready ones included).
	/// </summary>
	[Sync( SyncFlags.FromHost )] public int ClipShells { get; set; }
	[Sync( SyncFlags.FromHost )] public int Shells { get; set; }
	[Sync( SyncFlags.FromHost )] public bool GunReloading { get; set; }

	/// <summary>
	/// Where the gunner aims. Every machine turns the gun towards it by itself.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public Vector3 GunTarget { get; set; }

	TimeSince _sinceShot = 100;
	TimeSince _sinceReload;
	float _gunYaw;
	float _gunPitch;

	void RestoreGun()
	{
		Rockets = Definition?.Rockets?.Shells ?? 0;

		var gun = Definition?.Gun;
		if ( gun is null ) return;

		Shells = gun.Shells;
		ClipShells = Math.Min( gun.ClipSize, gun.Shells );
		GunReloading = false;
	}

	void AddShell()
	{
		var gun = Definition?.Gun;
		if ( gun is not null ) Shells = Math.Min( gun.Shells, Shells + Math.Max( 1, gun.Shells / 30 ) );
		if ( Definition?.Rockets is { } rockets && Rockets < rockets.Shells ) Rockets++;
	}

	/// <summary>
	/// Every machine, every frame: the gun turns towards the target at its own speed.
	/// </summary>
	void UpdateGun()
	{
		var gun = Definition?.Gun;
		if ( gun is null || !Gun.IsValid() || IsWrecked ) return;

		var yaw = 0f;
		var pitch = 0f;

		if ( Gunner.IsValid() && GunTarget != Vector3.Zero )
		{
			var angles = Rotation.LookAt( WorldTransform.PointToLocal( GunTarget ) - Gun.LocalPosition ).Angles();
			yaw = Math.Clamp( MathX.DeltaDegrees( 0f, angles.yaw ), -gun.MaxYaw, gun.MaxYaw );
			pitch = Math.Clamp( MathX.DeltaDegrees( 0f, angles.pitch ), gun.MinPitch, gun.MaxPitch );
		}
		else
		{
			// Nobody at the gun: it stays where it was left.
			return;
		}

		var step = gun.TurnSpeed * Time.Delta;
		// A gun that can't turn all the way round goes back through the front.
		var turn = gun.MaxYaw < 180f ? yaw - _gunYaw : MathX.DeltaDegrees( _gunYaw, yaw );
		_gunYaw += Math.Clamp( turn, -step, step );
		_gunPitch += Math.Clamp( pitch - _gunPitch, -step, step );
		Gun.LocalRotation = Rotation.From( _gunPitch, _gunYaw, 0f );
	}

	/// <summary>
	/// Host: aiming, reloading, firing.
	/// </summary>
	void TickGun( VehicleGunDefinition gun )
	{
		if ( GunReloading && _sinceReload >= gun.ReloadTime )
		{
			GunReloading = false;
			ClipShells = Math.Min( gun.ClipSize, Shells );
		}

		if ( !GunReloading && ClipShells <= 0 && Shells > 0 )
		{
			GunReloading = true;
			_sinceReload = 0;
		}

		var gunner = Gunner;
		var controls = gunner.IsValid() ? gunner.GetComponent<VehicleControls>() : null;
		if ( !controls.IsValid() ) return;

		if ( controls.AimPoint.IsFinite ) GunTarget = controls.AimPoint;

		if ( !controls.Fire || GunReloading || ClipShells <= 0 || _sinceShot < gun.Delay || Has( VehicleModules.Gun ) ) return;

		_sinceShot = 0;
		ClipShells--;
		Shells--;

		var muzzle = Muzzle.IsValid() ? Muzzle : Gun;
		if ( !muzzle.IsValid() ) return;

		if ( string.IsNullOrEmpty( gun.Projectile ) )
		{
			FireShell( gun, gunner, muzzle.WorldPosition, muzzle.WorldRotation.Forward );
			return;
		}

		Rocket.Launch( gun.Projectile, gunner, muzzle.WorldPosition, muzzle.WorldRotation.Forward,
			gun.Speed, gun.Damage, gun.BlastRadius, $"{Title}, {gun.Name.ToLower()}", GameObject );
		ShotSound( muzzle.WorldPosition );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShotSound( Vector3 position )
	{
		var sound = Definition?.Gun?.Sound;
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( sound ) ) return;
		Sound.Play( sound, position );
	}
}
