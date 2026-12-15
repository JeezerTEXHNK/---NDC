namespace MilitaryRP;

/// <summary>
/// Root of config/progression.json.
/// </summary>
public sealed class ProgressionConfig
{
	/// <summary>
	/// Short currency sign shown next to amounts: "₽".
	/// </summary>
	public string CurrencySign { get; set; } = "₽";

	public int MaxCharacterLevel { get; set; } = 100;
	public int MaxUnitLevel { get; set; } = 50;

	/// <summary>
	/// XP needed to go from level N to N+1 = XpBase × XpGrowth^(N-1), rounded.
	/// </summary>
	public float XpBase { get; set; } = 100;
	public float XpGrowth { get; set; } = 1.12f;

	/// <summary>
	/// Every this many minutes every player online gets <see cref="ServiceXp"/>.
	/// </summary>
	public float ServiceIntervalMinutes { get; set; } = 5;
	public int ServiceXp { get; set; } = 20;

	/// <summary>
	/// Salary every this many minutes: SalaryBase + SalaryPerRank × rank position (+ SalaryOfficerBonus for officers).
	/// </summary>
	public float SalaryIntervalMinutes { get; set; } = 15;
	public int SalaryBase { get; set; } = 50;
	public int SalaryPerRank { get; set; } = 10;
	public int SalaryOfficerBonus { get; set; } = 50;

	/// <summary>
	/// For killing a soldier of the other side (OPFOR vs army). Team kills give nothing.
	/// </summary>
	public int KillXp { get; set; } = 30;
	public int KillMoney { get; set; } = 10;

	/// <summary>
	/// Money for every new character level.
	/// </summary>
	public int LevelUpMoney { get; set; } = 100;

	public List<AwardDefinition> Awards { get; set; } = new();
}

/// <summary>
/// A medal or order. Given by staff (and officers, if allowed) from the player card.
/// </summary>
public sealed class AwardDefinition
{
	public string Id { get; set; }
	public string Name { get; set; }
	public string Description { get; set; }

	/// <summary>
	/// Material icon name: "military_tech", "star", "workspace_premium"...
	/// </summary>
	public string Icon { get; set; } = "military_tech";

	/// <summary>
	/// Ribbon / icon colour, "#c9a227".
	/// </summary>
	public string Color { get; set; } = "#c9a227";

	/// <summary>
	/// Bonus given together with the award.
	/// </summary>
	public int Xp { get; set; }
	public int Money { get; set; }

	/// <summary>
	/// Officers may give it to soldiers of their own unit below their rank. Otherwise administration only.
	/// </summary>
	public bool OfficersCanGive { get; set; }
}
