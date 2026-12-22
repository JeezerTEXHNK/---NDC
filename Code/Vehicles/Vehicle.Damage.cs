namespace MilitaryRP;

/// <summary>
/// Parts of a vehicle a blast can knock out (bit flags in <see cref="Vehicle.Broken"/>).
/// </summary>
public static class VehicleModules
{
	/// <summary>
	/// Half the speed and power.
	/// </summary>
	public const int Engine = 1;

	/// <summary>
	/// Wheels or tracks: can't drive at all. On a helicopter the tail rotor: it spins.
	/// </summary>
	public const int Running = 2;

	/// <summary>
	/// The gun doesn't fire.
	/// </summary>
	public const int Gun = 4;

	public static readonly int[] All = { Engine, Running, Gun };

	public static string Name( int module, bool aircraft ) => module switch
	{
		Engine => "двигатель",
		Running => aircraft ? "хвостовой винт" : "ходовая",
		Gun => "орудие",
		_ => ""
	};
}

public sealed partial class Vehicle
{
	public bool Has( int brokenModule ) => (Broken & brokenModule) != 0;

	/// <summary>
	/// "двигатель, ходовая", or empty.
	/// </summary>
	public string BrokenText => string.Join( ", ", VehicleModules.All.Where( Has ).Select( ModuleName ) );

	string ModuleName( int module ) => VehicleModules.Name( module, IsAircraft );

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || IsWrecked || Definition is not { } def ) return;

		var attacker = damage.Attacker?.GetComponent<Soldier>();
		var blast = damage.Tags.Has( Explosives.DamageTag );

		// With friendly fire off, a unit can't shoot up vehicles its own people sit in.
		if ( !WeaponCatalog.Combat.FriendlyFire && attacker.IsValid() )
		{
			foreach ( var seat in Seats )
			{
				if ( seat.Occupant is { } inside && inside != attacker && inside.UnitId == attacker.UnitId ) return;
			}
		}

		var amount = damage.Damage * (blast ? def.BlastDamage : def.BulletDamage);

		if ( blast ) HurtOccupants( damage );
		if ( amount <= 0 ) return;

		if ( blast && amount >= def.Health * 0.08f && Random.Shared.Float( 0f, 1f ) < def.ModuleChance )
			BreakModule( def );

		Hurt( amount, attacker, blast ? "взрыв" : null );
	}

	/// <summary>
	/// People in unprotected seats take half of a blast; armour stops it.
	/// </summary>
	void HurtOccupants( in DamageInfo damage )
	{
		foreach ( var seat in Seats )
		{
			if ( seat.Protected || seat.Occupant?.GetComponent<SoldierHealth>() is not { } health ) continue;

			var info = new DamageInfo
			{
				Damage = damage.Damage * 0.5f,
				Attacker = damage.Attacker,
				Weapon = damage.Weapon,
				Position = seat.WorldPosition,
			};
			info.Tags.Add( Explosives.DamageTag );
			info.Tags.Add( VehicleSeat.OccupantTag );
			((IDamageable)health).OnDamage( info );
		}
	}

	void BreakModule( VehicleDefinition def )
	{
		var intact = VehicleModules.All.Where( x => !Has( x ) && (x != VehicleModules.Gun || def.Gun is not null || def.Rockets is not null) ).ToArray();
		if ( intact.Length == 0 ) return;

		var module = Random.Shared.FromArray( intact );
		Broken |= module;
		TellOccupants( $"Повреждение: {ModuleName( module )}" );
	}

	void TellOccupants( string text )
	{
		foreach ( var seat in Seats )
			Notify.Send( seat.Occupant?.OwnerConnection, text );
	}

	/// <summary>
	/// Host: takes health away; at zero the vehicle blows up with everyone inside.
	/// </summary>
	void Hurt( float amount, Soldier attacker, string cause )
	{
		if ( amount <= 0 || IsWrecked ) return;

		Health = Math.Max( 0f, Health - amount );
		if ( Health > 0 ) return;

		IsWrecked = true;
		EngineOn = false;
		_sinceWrecked = 0;

		Log.Info( $"[MilitaryRP] {Title} уничтожена{(attacker.IsValid() ? $": {attacker}" : "")}{(cause is null ? "" : $" ({cause})")}" );

		if ( attacker.IsValid() && OwnerNumber != 0 && attacker.IsOpfor != OwnerIsOpfor )
			DailyTasks.Count( attacker, DailyTasks.Destroy );

		foreach ( var seat in Seats )
			seat.Occupant?.GetComponent<SoldierHealth>()?.Die( attacker, $"техника уничтожена: {Title}" );

		Garage.StartCooldown( OwnerNumber, Definition );
		Explosives.Blast( WorldPosition + Vector3.Up * 50f, 260f, 70f, 1f, attacker, Title, GameObject );
	}

	void OnWreckedChanged( bool was, bool now )
	{
		if ( !now ) return;

		foreach ( var renderer in GetComponentsInChildren<ModelRenderer>( true ) )
		{
			// People inside have already been taken out; only paint the vehicle's own parts.
			if ( renderer.GetComponentInParent<Soldier>() is null )
				renderer.Tint = new Color( 0.06f, 0.055f, 0.05f );
		}
	}

	// ---------- repair (host) ----------

	/// <summary>
	/// One use of a repair kit: a broken part first, then health. Returns false when nothing needed doing.
	/// </summary>
	public bool RepairWithKit( Soldier user, float amount )
	{
		var def = Definition;
		if ( !Networking.IsHost || IsWrecked || def is null ) return false;

		var caller = user.OwnerConnection;
		var broken = VehicleModules.All.FirstOrDefault( Has );

		if ( broken != 0 )
		{
			Broken &= ~broken;
			Notify.Send( caller, $"{Title}: исправлено — {ModuleName( broken )}" );
			TellOccupants( $"Исправлено: {ModuleName( broken )}" );
			DailyTasks.Count( user, DailyTasks.Repair, 100 );
			return true;
		}

		if ( Health >= def.Health )
		{
			Notify.Send( caller, $"{Title}: ремонт не нужен" );
			return false;
		}

		var before = Health;
		Health = Math.Min( def.Health, Health + Math.Max( amount, 1f ) );
		var repaired = (int)MathF.Ceiling( Health - before );
		Notify.Send( caller, $"{Title}: +{repaired} прочности ({Health:0} из {def.Health:0})" );
		DailyTasks.Count( user, DailyTasks.Repair, repaired );
		return true;
	}

	// ---------- repair truck (host) ----------

	TimeSince _sinceSupport;
	TimeSince _sinceShell;
	float _supportRepaired;

	void TickSupport( VehicleSupportDefinition support )
	{
		if ( _sinceSupport < 1f ) return;
		_sinceSupport = 0;

		if ( Body.Velocity.Length > 30f ) return;

		var engineer = Seats.Select( x => x.Occupant ).FirstOrDefault( x => VehicleCatalog.IsCrew( x, Definition ) );
		if ( !engineer.IsValid() ) return;

		var shells = _sinceShell >= support.ShellSeconds;
		if ( shells ) _sinceShell = 0;

		foreach ( var other in All.ToArray() )
		{
			if ( other == this || other.IsWrecked || other.Definition is not { } def ) continue;
			if ( other.WorldPosition.Distance( WorldPosition ) > support.Radius || other.Body.Velocity.Length > 30f ) continue;

			if ( other.Broken != 0 && Random.Shared.Float( 0f, 1f ) < 0.15f )
				other.Broken &= ~VehicleModules.All.First( other.Has );

			var before = other.Health;
			other.Health = Math.Min( def.Health, other.Health + support.Health );
			other.Fuel += BaseSupplies.TakeFuel( Math.Clamp( def.Fuel - other.Fuel, 0f, support.Fuel ) );

			// One thirtieth of the full set, paid from the base's stock like at the garage.
			var price = def.AmmoCost / 30f;
			if ( shells && other.ShellShare < 1f && BaseSupplies.HasAmmo( price ) )
			{
				BaseSupplies.TakeAmmo( price );
				other.AddShell();
			}

			_supportRepaired += other.Health - before;
		}

		if ( _supportRepaired >= 50f )
		{
			DailyTasks.Count( engineer, DailyTasks.Repair, (int)_supportRepaired );
			_supportRepaired = 0;
		}
	}
}
