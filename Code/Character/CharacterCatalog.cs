namespace MilitaryRP;

/// <summary>
/// Root of config/character.json: stamina, health regeneration, body parts, armor and perks.
/// </summary>
public sealed class CharacterConfig
{
	public StaminaSettings Stamina { get; set; } = new();
	public RegenSettings Regen { get; set; } = new();
	public FallSettings Fall { get; set; } = new();

	/// <summary>
	/// Damage multiplier by where the bullet hit. The head uses HeadshotMultiplier from weapons.json.
	/// </summary>
	public BodyPartSettings BodyParts { get; set; } = new();

	/// <summary>
	/// Armor and perks together never stop more than this many percent of the damage to one body part.
	/// </summary>
	public float MaxProtection { get; set; } = 75;

	public List<ArmorDefinition> Armor { get; set; } = new();

	/// <summary>
	/// One perk point for every this many character levels (level 2 → 1 point, level 10 → 5 points).
	/// </summary>
	public int PerkPointsEveryLevels { get; set; } = 2;

	/// <summary>
	/// Price of taking all perk points back. 0 = free.
	/// </summary>
	public int PerkResetPrice { get; set; } = 500;

	public List<PerkDefinition> Perks { get; set; } = new();
}

public sealed class StaminaSettings
{
	/// <summary>
	/// 0 turns stamina off: running and jumping are free.
	/// </summary>
	public float Max { get; set; } = 100;
	public float RunCostPerSecond { get; set; } = 12;
	public float JumpCost { get; set; } = 15;
	public float RegenPerSecond { get; set; } = 18;

	/// <summary>
	/// Seconds after running or jumping before stamina starts coming back.
	/// </summary>
	public float RegenDelay { get; set; } = 1;

	/// <summary>
	/// After running dry, running is allowed again only once stamina is back to this much.
	/// </summary>
	public float RecoverTo { get; set; } = 25;
}

public sealed class RegenSettings
{
	/// <summary>
	/// Seconds without taking damage before health starts coming back. 0 = no regeneration.
	/// </summary>
	public float Delay { get; set; } = 10;
	public float PerSecond { get; set; } = 2;

	/// <summary>
	/// Regeneration stops at this share of max health (1 = full).
	/// </summary>
	public float MaxFraction { get; set; } = 1;
}

public sealed class FallSettings
{
	/// <summary>
	/// Landing slower than this doesn't hurt, units per second (620 is a drop of about 5.5 m).
	/// </summary>
	public float SafeSpeed { get; set; } = 620;

	/// <summary>
	/// Damage per unit of speed above that. 0 = falling never hurts.
	/// </summary>
	public float DamagePerSpeed { get; set; } = 0.15f;
}

public sealed class BodyPartSettings
{
	public float Torso { get; set; } = 1;
	public float Arms { get; set; } = 0.75f;
	public float Legs { get; set; } = 0.75f;
}

/// <summary>
/// Protection worn as part of the uniform: every soldier of the listed units has it.
/// </summary>
public sealed class ArmorDefinition
{
	public string Id { get; set; }
	public string Name { get; set; }
	public string Icon { get; set; } = "shield";

	/// <summary>
	/// Units that wear it. Empty = everyone except <see cref="ExcludeUnits"/>.
	/// </summary>
	public List<string> Units { get; set; } = new();
	public List<string> ExcludeUnits { get; set; } = new();

	/// <summary>
	/// Percent of damage stopped, by body part.
	/// </summary>
	public float Head { get; set; }
	public float Torso { get; set; }
	public float Arms { get; set; }
	public float Legs { get; set; }

	public bool IsWornBy( string unitId )
	{
		if ( ExcludeUnits?.Contains( unitId ) ?? false ) return false;
		return Units is not { Count: > 0 } || Units.Contains( unitId );
	}

	public float Protection( BodyPart part ) => part switch
	{
		BodyPart.Head => Head,
		BodyPart.Torso => Torso,
		BodyPart.Arms => Arms,
		BodyPart.Legs => Legs,
		_ => 0
	};

	/// <summary>
	/// "голова −25%, торс −30%"
	/// </summary>
	public string ProtectionText()
	{
		var parts = new List<string>();
		foreach ( var part in BodyParts.All )
		{
			var value = Protection( part );
			if ( value > 0 ) parts.Add( $"{BodyParts.Name( part )} −{value:0}%" );
		}

		return string.Join( ", ", parts );
	}
}

/// <summary>
/// A perk bought with perk points. What it does is decided by its Id (see <see cref="Perks"/>);
/// the numbers and texts come from the config.
/// </summary>
public sealed class PerkDefinition
{
	public string Id { get; set; }
	public string Name { get; set; }
	public string Icon { get; set; } = "star";

	/// <summary>
	/// What the perk gives; {0} becomes the total value: "+{0} к максимальному здоровью".
	/// </summary>
	public string Effect { get; set; }

	public float PerLevel { get; set; } = 1;
	public int MaxLevel { get; set; } = 5;

	public string EffectText( int level ) => (Effect ?? "{0}").Replace( "{0}", (PerLevel * level).ToString( "0.#" ) );
}

public static class CharacterCatalog
{
	public const string ConfigPath = "config/character.json";

	/// <summary>
	/// Perk ids the code knows what to do with.
	/// </summary>
	public static readonly string[] KnownPerks = { "health", "regen", "damage", "head", "torso", "arms", "legs", "stamina", "spread", "aim", "recoil" };

	static CharacterConfig _config;

	public static CharacterConfig Config
	{
		get
		{
			if ( _config is null ) Load();
			return _config;
		}
	}

	public static void Load()
	{
		CharacterConfig config = null;

		try
		{
			if ( FileSystem.Mounted.FileExists( ConfigPath ) )
				config = FileSystem.Mounted.ReadJson<CharacterConfig>( ConfigPath );
		}
		catch ( Exception e )
		{
			Log.Error( $"[MilitaryRP] {ConfigPath} is not valid JSON: {e.Message}" );
		}

		if ( config is null ) Log.Error( $"[MilitaryRP] Could not read {ConfigPath}, using defaults." );

		config ??= new CharacterConfig();
		config.Stamina ??= new();
		config.Regen ??= new();
		config.Fall ??= new();
		config.BodyParts ??= new();
		config.Armor ??= new();
		config.Perks ??= new();

		config.Armor.RemoveAll( x => string.IsNullOrEmpty( x?.Id ) );
		config.Perks.RemoveAll( x => string.IsNullOrEmpty( x?.Id ) );

		foreach ( var perk in config.Perks )
		{
			if ( !KnownPerks.Contains( perk.Id ) )
				Log.Warning( $"[MilitaryRP] Perk '{perk.Id}' in {ConfigPath} does nothing: known ids are {string.Join( ", ", KnownPerks )}." );
		}

		_config = config;
	}

	public static PerkDefinition GetPerk( string id ) => Config.Perks.FirstOrDefault( x => x.Id == id );

	/// <summary>
	/// Armor worn by soldiers of this unit.
	/// </summary>
	public static IEnumerable<ArmorDefinition> ArmorFor( string unitId ) => Config.Armor.Where( x => x.IsWornBy( unitId ) );
}
