namespace MilitaryRP;

/// <summary>
/// Which full-screen menus are open on this client. Only one at a time: opening one closes the other.
/// While a menu is open its panel takes the mouse (cursor shown, clicks don't fire the weapon).
/// </summary>
public static class GameMenus
{
	public static bool ScoreboardOpen { get; private set; }

	/// <summary>
	/// Character number of the player whose card is shown in the scoreboard, 0 = none.
	/// </summary>
	public static int SelectedNumber { get; set; }

	/// <summary>
	/// The armory whose menu is open (GameObject id), or null.
	/// </summary>
	public static Guid? ArmoryId { get; private set; }

	public static bool AnyOpen => ScoreboardOpen || ArmoryId.HasValue;

	public static void ToggleScoreboard()
	{
		if ( ScoreboardOpen )
		{
			ScoreboardOpen = false;
			return;
		}

		ArmoryId = null;
		ScoreboardOpen = true;
	}

	public static void OpenArmory( Guid armoryId )
	{
		ScoreboardOpen = false;
		ArmoryId = armoryId;
	}

	public static void CloseArmory() => ArmoryId = null;

	public static void CloseAll()
	{
		ScoreboardOpen = false;
		ArmoryId = null;
	}
}
