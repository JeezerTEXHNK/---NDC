namespace MilitaryRP;

/// <summary>
/// What equipment does when used. Host only, called by <see cref="MilitaryWeapon"/> after it has checked
/// the user, the distance and the uses left. Returns true when a use should be spent.
/// </summary>
public static class Equipment
{
	public const string Medkit = "medkit";
	public const string AmmoPack = "ammo_pack";
	public const string Handcuffs = "handcuffs";
	public const string Grenades = "grenades";
	public const string C4 = "c4";
	public const string Tripwire = "tripwire";
	public const string Binoculars = "binoculars";
	public const string RepairKit = "repair_kit";

	/// <summary>
	/// Every equipment Kind the game understands.
	/// </summary>
	public static readonly string[] KnownKinds = { Medkit, AmmoPack, Handcuffs, Grenades, C4, Tripwire, Binoculars, RepairKit };

	/// <summary>
	/// Does this button use the item on its holder rather than on whoever he looks at?
	/// </summary>
	public static bool TargetsSelf( string kind, bool secondary ) => kind == Medkit && secondary;

	public static bool Use( WeaponDefinition def, Soldier user, Soldier target, bool secondary )
	{
		return def.Kind switch
		{
			Medkit => Heal( def, user, target ),
			AmmoPack => GiveAmmo( user, target ),
			Handcuffs => secondary ? Police.Uncuff( user, target ) : Police.Cuff( user, target ),
			_ => false
		};
	}

	static bool Heal( WeaponDefinition def, Soldier user, Soldier target )
	{
		var health = target.GetComponent<SoldierHealth>();
		var caller = user.OwnerConnection;
		if ( !health.IsValid() ) return false;

		if ( health.IsDead )
		{
			Notify.Send( caller, "Боец погиб, аптечка не поможет" );
			return false;
		}

		if ( health.Health >= health.MaxHealth )
		{
			Notify.Send( caller, target == user ? "Вы не ранены" : $"{target.Nick} не ранен" );
			return false;
		}

		var before = health.Health;
		health.SetHealth( MathF.Min( health.MaxHealth, health.Health + MathF.Max( def.Amount, 1 ) ) );
		var healed = (health.Health - before).CeilToInt();

		if ( target == user )
		{
			Notify.Send( caller, $"+{healed} здоровья" );
		}
		else
		{
			Notify.Send( caller, $"Вы оказали помощь: {target.Nick} +{healed} здоровья" );
			Notify.Send( target.OwnerConnection, $"{user.Nick} оказал вам помощь: +{healed} здоровья" );
			DailyTasks.Count( user, DailyTasks.Heal, healed );
		}

		return true;
	}

	static bool GiveAmmo( Soldier user, Soldier target )
	{
		var caller = user.OwnerConnection;

		if ( target == user )
		{
			Notify.Send( caller, "Патроны себе — в оружейной" );
			return false;
		}

		if ( target.GetComponent<SoldierHealth>() is { IsDead: true } ) return false;

		var inventory = target.GetComponent<BaseInventoryComponent>();
		if ( !inventory.IsValid() ) return false;

		var given = false;
		// Rockets only come from the armory.
		foreach ( var weapon in Loadout.Weapons( target ).Where( x => !x.IsEquipment && !x.IsLauncher ) )
		{
			var ammo = weapon.PrimaryAmmoType;
			if ( ammo is null ) continue;

			var have = inventory.GetAmmo( ammo );
			if ( have >= weapon.StartingAmmo ) continue;

			inventory.SetAmmo( ammo, weapon.StartingAmmo );
			given = true;
		}

		if ( !given )
		{
			Notify.Send( caller, $"У {target.Nick} полный боекомплект" );
			return false;
		}

		Notify.Send( caller, $"Вы пополнили патроны: {target.Nick}" );
		Notify.Send( target.OwnerConnection, $"{user.Nick} пополнил вам патроны" );
		DailyTasks.Count( user, DailyTasks.Resupply );
		return true;
	}
}
