namespace MilitaryRP;

/// <summary>
/// Root of config/weapons.json.
/// </summary>
public sealed class WeaponConfig
{
	public CombatSettings Combat { get; set; } = new();
	public List<WeaponDefinition> Weapons { get; set; } = new();
}

/// <summary>
/// Server-wide combat rules.
/// </summary>
public sealed class CombatSettings
{
	public float MaxHealth { get; set; } = 100;

	/// <summary>
	/// Seconds a dead soldier must wait before he can respawn.
	/// </summary>
	public float RespawnDelay { get; set; } = 5;

	/// <summary>
	/// Damage multiplier for hits on the head hitbox.
	/// </summary>
	public float HeadshotMultiplier { get; set; } = 2;

	/// <summary>
	/// Can soldiers of the same unit hurt each other.
	/// </summary>
	public bool FriendlyFire { get; set; } = true;

	/// <summary>
	/// Members of these units may send a handcuffed soldier to the detention cell (изолятор).
	/// </summary>
	public List<string> PoliceUnits { get; set; } = new() { "military_police" };

	/// <summary>
	/// Longest arrest the military police may give, in seconds. Administration and event masters have no limit.
	/// </summary>
	public int PoliceMaxArrestSeconds { get; set; } = 3600;

	/// <summary>
	/// Walking and running speed of a handcuffed soldier.
	/// </summary>
	public float CuffedSpeed { get; set; } = 70;

	/// <summary>
	/// Share of the walking speed left while aiming down the sights.
	/// </summary>
	public float AimWalkSpeed { get; set; } = 0.65f;
}

/// <summary>
/// One weapon from config/weapons.json. Everything a server owner may want to balance lives here,
/// the C# side only reads it.
/// </summary>
public sealed class WeaponDefinition
{
	public string Id { get; set; }
	public string Name { get; set; }

	/// <summary>
	/// Empty for a firearm. "launcher" is a firearm that fires rockets (see <see cref="Projectile"/>).
	/// Equipment: "medkit" (ЛКМ heals the soldier you look at, ПКМ yourself),
	/// "ammo_pack" (ЛКМ refills the ammo of the soldier you look at), "handcuffs" (ЛКМ cuff, ПКМ uncuff),
	/// "grenades" (ЛКМ throw, ПКМ short throw, R next type; counts in <see cref="Grenades"/>),
	/// "c4" (ЛКМ plant, ПКМ detonate all), "tripwire" (ЛКМ set up, ПКМ remove your own),
	/// "binoculars" (ПКМ zoom, ЛКМ mark the target for the unit),
	/// "repair_kit" (ЛКМ on a vehicle: fixes a broken part or adds Amount of health).
	/// For equipment ClipSize is the number of uses (0 = unlimited), refilled at the armory.
	/// </summary>
	public string Kind { get; set; }

	/// <summary>
	/// "grenades": how many of each type from config/explosives.json, e.g. { "frag": 2, "smoke": 1 }.
	/// </summary>
	public Dictionary<string, int> Grenades { get; set; }

	/// <summary>
	/// "launcher", "c4", "tripwire": blast radius (units). Damage is the damage in the centre.
	/// </summary>
	public float BlastRadius { get; set; } = 250;

	/// <summary>
	/// "c4", "tripwire": how many one soldier may have set up at once.
	/// </summary>
	public int MaxPlaced { get; set; } = 3;

	/// <summary>
	/// "launcher": prefab of the rocket in flight, "c4" / "tripwire": prefab of the placed charge.
	/// </summary>
	public string Projectile { get; set; }

	/// <summary>
	/// "launcher": rocket speed, units per second.
	/// </summary>
	public float ProjectileSpeed { get; set; } = 2200;

	/// <summary>
	/// Equipment: health restored (medkit), field of view when zoomed (binoculars). Unused by firearms.
	/// </summary>
	public float Amount { get; set; }

	/// <summary>
	/// Equipment: how far the target may be.
	/// </summary>
	public float UseRange { get; set; } = 120;

	/// <summary>
	/// A rocket launcher: shoots and reloads like a firearm.
	/// </summary>
	public bool IsLauncher => Kind == "launcher";

	public bool IsEquipment => !string.IsNullOrEmpty( Kind ) && !IsLauncher;

	/// <summary>
	/// Hotbar slot, starting at 1 (keys 1..9).
	/// </summary>
	public int Slot { get; set; } = 1;

	/// <summary>
	/// Prefab with a BaseWeaponModel, attached to the player's hand.
	/// </summary>
	public string WorldModel { get; set; }

	/// <summary>
	/// Optional fine-tuning of the model inside the world model prefab (relative to the hand):
	/// offset forward/left/up, angles pitch/yaw/roll, uniform scale (0 = keep the prefab's).
	/// Find values in game with mrp_weapon_pose and paste them here.
	/// </summary>
	public List<float> ModelOffset { get; set; }
	public List<float> ModelAngles { get; set; }
	public float ModelScale { get; set; }

	/// <summary>
	/// Where the weapon sits in front of the camera in first person: forward, left, up.
	/// Empty = a default for the hold type.
	/// </summary>
	public List<float> FirstPersonOffset { get; set; }

	/// <summary>
	/// Animation hold type: pistol, pistol_two_handed, smg, rifle, shotgun, shoulder, melee...
	/// </summary>
	public string HoldType { get; set; } = "rifle";

	/// <summary>
	/// Path to a .ammo resource. Weapons with the same ammo type share the reserve.
	/// </summary>
	public string AmmoType { get; set; }

	public int ClipSize { get; set; } = 30;

	/// <summary>
	/// Reserve ammo given with the weapon (and restored at the armory).
	/// </summary>
	public int ReserveAmmo { get; set; } = 90;

	/// <summary>
	/// Damage per pellet.
	/// </summary>
	public float Damage { get; set; } = 20;
	public int Pellets { get; set; } = 1;
	public float Range { get; set; } = 4096;
	public float Force { get; set; } = 300;

	/// <summary>
	/// Seconds between shots.
	/// </summary>
	public float Delay { get; set; } = 0.1f;
	public bool Automatic { get; set; } = true;

	/// <summary>
	/// Base spread in degrees, growth per shot and recovery speed.
	/// </summary>
	public float Spread { get; set; } = 0.2f;
	public float SpreadGrowth { get; set; } = 1.5f;
	public float SpreadRecovery { get; set; } = 0.2f;

	/// <summary>
	/// ПКМ: how much the view is magnified (1 = this weapon can't be aimed), how long raising it takes,
	/// and what share of the spread is left when aimed.
	/// </summary>
	public float AimZoom { get; set; } = 1.35f;
	public float AimTime { get; set; } = 0.22f;
	public float AimSpread { get; set; } = 0.35f;

	/// <summary>
	/// Optical scope: aiming shows a reticle over the whole screen instead of the gun.
	/// </summary>
	public bool Scope { get; set; }

	/// <summary>
	/// How far below the line of sight the gun sits when aimed (negative), 0 = measured from the model.
	/// </summary>
	public float AimHeight { get; set; }

	/// <summary>
	/// Degrees the view climbs per shot.
	/// </summary>
	public float Recoil { get; set; } = 0.6f;

	public float ReloadTime { get; set; } = 2;

	/// <summary>
	/// Shell-by-shell reloading (shotguns). ReloadTime is then the time per shell.
	/// </summary>
	public bool IncrementalReload { get; set; }

	public float DeployTime { get; set; } = 0.3f;

	public string AttackSound { get; set; }
	public string DryFireSound { get; set; } = "sounds/weapons/mrp_dry_fire.sound";

	/// <summary>
	/// Units allowed to take this weapon. Empty = every unit.
	/// </summary>
	public List<string> Units { get; set; } = new();

	/// <summary>
	/// Only for these services, in units that have services ("engineers"). Empty = every service.
	/// </summary>
	public List<string> Services { get; set; } = new();

	/// <summary>
	/// Lowest rank allowed (on the soldier's own rank ladder). Empty = any rank.
	/// </summary>
	public string MinRank { get; set; }

	/// <summary>
	/// Given automatically on every spawn to everyone allowed to have it.
	/// Other weapons are taken from an armory.
	/// </summary>
	public bool SpawnWith { get; set; }
}
