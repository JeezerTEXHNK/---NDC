namespace MilitaryRP;

/// <summary>
/// Host-side helpers that give and take weapons. Every check against weapons.json access rules happens here.
/// </summary>
public static class Loadout
{
	static BaseInventoryComponent InventoryOf( Soldier soldier ) => soldier?.GetComponent<BaseInventoryComponent>();

	public static IEnumerable<MilitaryWeapon> Weapons( Soldier soldier )
		=> InventoryOf( soldier )?.Items.OfType<MilitaryWeapon>() ?? Enumerable.Empty<MilitaryWeapon>();

	/// <summary>
	/// Gives the weapon, or refills it when the soldier already has one. Ignores access rules (admin use);
	/// call <see cref="WeaponCatalog.CheckAccess"/> first where they matter.
	/// One weapon per slot: with <paramref name="replace"/> a weapon already in that slot is handed in
	/// (the armory's "Взять", mrp_give), otherwise the slot is left alone and false is returned.
	/// </summary>
	public static bool Give( Soldier soldier, WeaponDefinition def, bool replace = false )
	{
		if ( !Networking.IsHost || def is null ) return false;

		// Cuffed or in the cell: no weapons.
		if ( soldier is null || soldier.IsRestrained ) return false;

		var inventory = InventoryOf( soldier );
		if ( !inventory.IsValid() ) return false;

		var existing = Weapons( soldier ).FirstOrDefault( x => x.WeaponId == def.Id );
		if ( existing.IsValid() )
		{
			Refill( inventory, existing );
			return true;
		}

		var occupant = inventory.GetSlot( def.Slot - 1 );
		if ( occupant.IsValid() )
		{
			if ( !replace ) return false;
			inventory.Remove( occupant );
		}

		return MilitaryWeapon.Create( def, inventory ).IsValid();
	}

	/// <summary>
	/// Full magazine and at least the configured reserve.
	/// </summary>
	static void Refill( BaseInventoryComponent inventory, MilitaryWeapon weapon )
	{
		if ( weapon.UsesClips )
			weapon.Clip1 = weapon.ClipMaxSize;

		var ammo = weapon.PrimaryAmmoType;
		if ( ammo is not null && inventory.GetAmmo( ammo ) < weapon.StartingAmmo )
			inventory.SetAmmo( ammo, weapon.StartingAmmo );
	}

	/// <summary>
	/// What every soldier of this unit/rank gets on spawn.
	/// </summary>
	public static void GiveSpawnLoadout( Soldier soldier )
	{
		foreach ( var def in WeaponCatalog.SpawnLoadout( soldier ) )
			Give( soldier, def );
	}

	/// <summary>
	/// Armory: everything the soldier may carry, refilled. Returns the names of what was handed out.
	/// </summary>
	public static List<string> GiveArmoryLoadout( Soldier soldier, IReadOnlyCollection<string> onlyThese = null )
	{
		var given = new List<string>();

		foreach ( var def in WeaponCatalog.Allowed( soldier ) )
		{
			if ( onlyThese is { Count: > 0 } && !onlyThese.Contains( def.Id ) ) continue;
			if ( Give( soldier, def ) ) given.Add( def.Name );
		}

		return given;
	}

	/// <summary>
	/// Takes away weapons the soldier is no longer allowed (after a unit or rank change).
	/// </summary>
	public static void StripForbidden( Soldier soldier )
	{
		var inventory = InventoryOf( soldier );
		if ( !Networking.IsHost || !inventory.IsValid() ) return;

		foreach ( var weapon in Weapons( soldier ).ToArray() )
		{
			if ( !WeaponCatalog.CanUse( soldier, weapon.Definition ) )
				inventory.Remove( weapon );
		}
	}

	/// <summary>
	/// Takes away every weapon and all reserve ammo (death).
	/// </summary>
	public static void StripAll( Soldier soldier )
	{
		var inventory = InventoryOf( soldier );
		if ( !Networking.IsHost || !inventory.IsValid() ) return;

		inventory.ForceHolster();

		foreach ( var item in inventory.Items.ToArray() )
			inventory.Remove( item );

		foreach ( var path in WeaponCatalog.Weapons.Select( x => x.AmmoType ).Where( x => !string.IsNullOrEmpty( x ) ).Distinct() )
		{
			var ammo = ResourceLibrary.Get<BaseAmmoResource>( path );
			if ( ammo is not null ) inventory.SetAmmo( ammo, 0 );
		}
	}
}
