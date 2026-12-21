namespace MilitaryRP;

/// <summary>
/// What every client hears, and the gun it sees turning. Runs on everyone from the synced state.
/// </summary>
public sealed partial class Vehicle
{
	SoundHandle _engine;
	SoundHandle _horn;
	bool _engineWasOn;
	float _revs;

	protected override void OnUpdate()
	{
		UpdateRotor();
		UpdateGun();

		if ( Application.IsDedicatedServer ) return;

		if ( IsAircraft ) UpdateRotorSound();
		else UpdateEngineSound();
		UpdateHorn();
	}

	void UpdateEngineSound()
	{
		var def = Definition;
		var on = EngineOn && !IsWrecked && def is not null;

		if ( on && !_engineWasOn )
			Sound.Play( "sounds/vehicles/mrp_engine_start.sound", WorldPosition );
		_engineWasOn = on;

		if ( !on )
		{
			if ( _engine is not null )
			{
				_engine.Stop( 0.4f );
				_engine = null;
			}

			_revs = 0;
			return;
		}

		if ( !_engine.IsValid() )
			_engine = Sound.Play( "sounds/vehicles/mrp_engine_idle.sound", WorldPosition );
		if ( !_engine.IsValid() ) return;

		// Revs climb through "gears": up with speed, dropping back a little at each change.
		var fraction = Math.Clamp( MathF.Abs( Speed ) / MathF.Max( def.MaxSpeed * VehicleCatalog.KmhToUnits, 1f ), 0f, 1f );
		var gear = fraction * 4f;
		var revs = fraction < 0.02f ? 0f : 0.35f + 0.4f * (gear - MathF.Floor( gear )) + 0.25f * fraction;
		_revs = MathX.Lerp( _revs, revs, Math.Clamp( Time.Delta * 5f, 0f, 1f ) );

		_engine.Position = WorldPosition;
		_engine.Pitch = def.EnginePitch * (1f + _revs * 1.1f);
		_engine.Volume = Math.Clamp( VehicleCatalog.Config.EngineVolume, 0f, 1f ) * (0.6f + 0.4f * _revs);
	}

	/// <summary>
	/// The rotor is heard for as long as it turns, engine or not.
	/// </summary>
	void UpdateRotorSound()
	{
		if ( RotorSpeed < 0.05f )
		{
			if ( _engine is not null )
			{
				_engine.Stop( 0.4f );
				_engine = null;
			}

			return;
		}

		if ( !_engine.IsValid() )
			_engine = Sound.Play( "sounds/vehicles/mrp_rotor.sound", WorldPosition );
		if ( !_engine.IsValid() ) return;

		_engine.Position = WorldPosition;
		_engine.Pitch = (Definition?.EnginePitch ?? 1f) * (0.35f + 0.65f * RotorSpeed);
		_engine.Volume = Math.Clamp( VehicleCatalog.Config.EngineVolume, 0f, 1f ) * RotorSpeed;
	}

	void UpdateHorn()
	{
		var driver = Driver;
		var pressed = !IsWrecked && driver.IsValid() && driver.GetComponent<VehicleControls>() is { Horn: true };

		if ( !pressed )
		{
			if ( _horn is not null )
			{
				_horn.Stop( 0.1f );
				_horn = null;
			}

			return;
		}

		_horn ??= Sound.Play( "sounds/vehicles/mrp_horn.sound", WorldPosition );
		if ( _horn.IsValid() ) _horn.Position = WorldPosition;
	}

	protected override void OnDisabled()
	{
		_engine?.Stop( 0.1f );
		_engine = null;
		_horn?.Stop( 0.1f );
		_horn = null;
	}
}
