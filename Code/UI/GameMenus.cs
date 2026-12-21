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

	/// <summary>
	/// The garage whose menu is open (GameObject id), or null.
	/// </summary>
	public static Guid? GarageId { get; private set; }

	/// <summary>
	/// Radial menu (Q).
	/// </summary>
	public static bool RadialOpen { get; private set; }

	/// <summary>
	/// Main menu (F1): profile, perks, help.
	/// </summary>
	public static bool MainMenuOpen { get; private set; }

	public static bool AnyOpen => ScoreboardOpen || ArmoryId.HasValue || GarageId.HasValue || RadialOpen || MainMenuOpen;

	public static void ToggleMainMenu()
	{
		if ( MainMenuOpen )
		{
			MainMenuOpen = false;
			return;
		}

		CloseAll();
		MainMenuOpen = true;
	}

	public static void ToggleScoreboard()
	{
		if ( ScoreboardOpen )
		{
			ScoreboardOpen = false;
			return;
		}

		CloseAll();
		ScoreboardOpen = true;
	}

	/// <summary>
	/// Open the scoreboard on someone's card (he showed us his military ID).
	/// </summary>
	public static void ShowCard( int number )
	{
		CloseAll();
		ScoreboardOpen = true;
		SelectedNumber = number;
	}

	public static void ToggleRadial()
	{
		if ( RadialOpen )
		{
			RadialOpen = false;
			return;
		}

		CloseAll();
		RadialOpen = true;
	}

	public static void CloseRadial() => RadialOpen = false;

	/// <summary>
	/// mrp_menu — main menu, in case F1 is taken by something else.
	/// </summary>
	[ConCmd( "mrp_menu" )]
	public static void MainMenuCmd() => ToggleMainMenu();

	public static void OpenArmory( Guid armoryId )
	{
		CloseAll();
		ArmoryId = armoryId;
	}

	public static void OpenGarage( Guid garageId )
	{
		CloseAll();
		GarageId = garageId;
	}

	public static void CloseGarage() => GarageId = null;

	public static void CloseArmory() => ArmoryId = null;

	public static void CloseAll()
	{
		ScoreboardOpen = false;
		RadialOpen = false;
		MainMenuOpen = false;
		ArmoryId = null;
		GarageId = null;
	}
}
