namespace MilitaryRP;

/// <summary>
/// Loads config/weapons.json and decides who may carry which weapon.
/// </summary>
public static class WeaponCatalog
{
	public const string ConfigPath = "config/weapons.json";

	static WeaponConfig _config;
	static Dictionary<string, WeaponDefinition> _weapons = new();

	public static bool IsLoaded => _config is not null;

	public static CombatSettings Combat
	{
		get
		{
			EnsureLoaded();
			return _config.Combat ?? new CombatSettings();
		}
	}

	public static IReadOnlyList<WeaponDefinition> Weapons
	{
		get
		{
			EnsureLoaded();
			return _config.Weapons;
		}
	}

	public static void EnsureLoaded()
	{
		if ( IsLoaded ) return;
		Load();
	}

	public static void Load()
	{
		WeaponConfig config = null;

		try
		{
			if ( FileSystem.Mounted.FileExists( ConfigPath ) )
				config = FileSystem.Mounted.ReadJson<WeaponConfig>( ConfigPath );
		}
		catch ( Exception e )
		{
			Log.Error( $"[MilitaryRP] {ConfigPath} is not valid JSON: {e.Message}" );
		}

		if ( config is null )
		{
			Log.Error( $"[MilitaryRP] Could not read {ConfigPath}, no weapons available." );
			config = new WeaponConfig();
		}

		config.Weapons ??= new();
		config.Combat ??= new();

		_config = config;
		_weapons = new();

		foreach ( var weapon in config.Weapons )
		{
			if ( string.IsNullOrWhiteSpace( weapon.Id ) )
			{
				Log.Warning( $"[MilitaryRP] A weapon in {ConfigPath} has no Id, skipped." );
				continue;
			}

			if ( !_weapons.TryAdd( weapon.Id, weapon ) )
				Log.Warning( $"[MilitaryRP] Weapon id '{weapon.Id}' is used twice in {ConfigPath}." );

			weapon.Units ??= new();
			Validate( weapon );
		}

		Log.Info( $"[MilitaryRP] Loaded {_weapons.Count} weapons." );
	}

	static void Validate( WeaponDefinition weapon )
	{
		// Equipment may have no model at all.
		var needsModel = !weapon.IsEquipment || !string.IsNullOrEmpty( weapon.WorldModel );
		if ( needsModel && (string.IsNullOrEmpty( weapon.WorldModel ) || GameObject.GetPrefab( weapon.WorldModel ) is null) )
			Log.Warning( $"[MilitaryRP] Weapon '{weapon.Id}': world model '{weapon.WorldModel}' not found." );

		if ( weapon.IsEquipment && weapon.Kind is not (Equipment.Medkit or Equipment.AmmoPack or Equipment.Handcuffs) )
			Log.Warning( $"[MilitaryRP] Weapon '{weapon.Id}': unknown Kind '{weapon.Kind}' (medkit, ammo_pack, handcuffs)." );

		if ( weapon.FirstPersonOffset is { Count: > 0 and not 3 } )
			Log.Warning( $"[MilitaryRP] Weapon '{weapon.Id}': FirstPersonOffset needs 3 numbers [forward, left, up]." );

		if ( !string.IsNullOrEmpty( weapon.AmmoType ) && ResourceLibrary.Get<BaseAmmoResource>( weapon.AmmoType ) is null )
			Log.Warning( $"[MilitaryRP] Weapon '{weapon.Id}': ammo type '{weapon.AmmoType}' not found." );

		foreach ( var sound in new[] { weapon.AttackSound, weapon.DryFireSound } )
		{
			if ( !string.IsNullOrEmpty( sound ) && ResourceLibrary.Get<SoundEvent>( sound ) is null )
				Log.Warning( $"[MilitaryRP] Weapon '{weapon.Id}': sound '{sound}' not found." );
		}

		if ( weapon.Slot < 1 || weapon.Slot > 6 )
			Log.Warning( $"[MilitaryRP] Weapon '{weapon.Id}': slot must be 1..6." );

		foreach ( var unitId in weapon.Units )
		{
			if ( UnitCatalog.GetUnit( unitId ) is null )
				Log.Warning( $"[MilitaryRP] Weapon '{weapon.Id}': unknown unit '{unitId}'." );
		}
	}

	public static WeaponDefinition Get( string id )
	{
		if ( string.IsNullOrEmpty( id ) ) return null;
		EnsureLoaded();
		return _weapons.GetValueOrDefault( id );
	}

	/// <summary>
	/// Null when the soldier may carry the weapon, otherwise the reason.
	/// </summary>
	public static string CheckAccess( Soldier soldier, WeaponDefinition weapon )
	{
		if ( weapon is null ) return "Нет такого оружия";
		if ( soldier is null ) return "Игрок не найден";

		if ( weapon.Units.Count > 0 && !weapon.Units.Contains( soldier.UnitId ) )
			return "Оружие не положено вашему подразделению";

		if ( !string.IsNullOrEmpty( weapon.MinRank ) )
		{
			var required = UnitCatalog.GetRankIndex( soldier.Unit, weapon.MinRank );

			// The required rank isn't on this unit's ladder at all: not allowed.
			if ( required < 0 || soldier.RankIndex < required )
				return "Не хватает звания";
		}

		return null;
	}

	public static bool CanUse( Soldier soldier, WeaponDefinition weapon ) => CheckAccess( soldier, weapon ) is null;

	/// <summary>
	/// Weapons this soldier gets on every spawn.
	/// </summary>
	public static IEnumerable<WeaponDefinition> SpawnLoadout( Soldier soldier )
		=> Weapons.Where( x => x.SpawnWith && CanUse( soldier, x ) );

	/// <summary>
	/// Everything this soldier may take from an armory.
	/// </summary>
	public static IEnumerable<WeaponDefinition> Allowed( Soldier soldier )
		=> Weapons.Where( x => CanUse( soldier, x ) );
}
