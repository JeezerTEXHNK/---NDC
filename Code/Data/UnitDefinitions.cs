namespace MilitaryRP;

/// <summary>
/// Root of config/units.json: rank ladders and units.
/// Everything here is plain data so that names can be changed without touching code.
/// </summary>
public sealed class UnitConfig
{
	public List<RankLadder> RankLadders { get; set; } = new();
	public List<UnitDefinition> Units { get; set; } = new();
}

/// <summary>
/// An ordered list of ranks. Index 0 is the lowest rank.
/// </summary>
public sealed class RankLadder
{
	public string Id { get; set; }
	public List<RankDefinition> Ranks { get; set; } = new();
}

public sealed class RankDefinition
{
	public string Id { get; set; }
	public string Name { get; set; }

	/// <summary>
	/// Officers may promote and transfer soldiers inside their own unit,
	/// up to (but not including) their own rank.
	/// </summary>
	public bool IsOfficer { get; set; }
}

/// <summary>
/// A service (specialisation) inside a unit, e.g. aviation / tanks / engineers inside the vehicle regiment.
/// </summary>
public sealed class ServiceDefinition
{
	public string Id { get; set; }
	public string Name { get; set; }
	public string Description { get; set; }
	public List<string> Positions { get; set; } = new();
}

public sealed class UnitDefinition
{
	public string Id { get; set; }
	public string Name { get; set; }
	public string ShortName { get; set; }
	public string Description { get; set; }

	/// <summary>
	/// Character level required to join this unit.
	/// </summary>
	public int RequiredLevel { get; set; }

	/// <summary>
	/// New players are put into the default unit.
	/// </summary>
	public bool IsDefault { get; set; }

	/// <summary>
	/// Event-only side (OPFOR). Only admins / event masters can assign it.
	/// </summary>
	public bool IsEvent { get; set; }

	/// <summary>
	/// Maximum number of members, 0 means unlimited (special forces have 4 places).
	/// </summary>
	public int MaxMembers { get; set; }

	/// <summary>
	/// A conscript may join by himself (F1 → Подразделения) while no officer of this unit is on the server.
	/// </summary>
	public bool SelfEnlist { get; set; }

	public string RankLadder { get; set; } = "army";

	/// <summary>
	/// Rank given to a soldier when he joins the unit.
	/// </summary>
	public string StartRank { get; set; }

	public List<ServiceDefinition> Services { get; set; } = new();
	public List<string> Positions { get; set; } = new();

	public bool HasServices => Services is { Count: > 0 };

	public ServiceDefinition GetService( string id ) => Services?.FirstOrDefault( x => x.Id == id );
}
