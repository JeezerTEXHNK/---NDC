namespace MilitaryRP;

/// <summary>
/// Where player records are kept. Phase 0 uses <see cref="LocalPlayerStore"/> (files on the host);
/// later this is swapped for an HTTP backend with a real database without touching game code.
/// </summary>
public interface IPlayerStore
{
	/// <summary>
	/// Returns the saved record, or null if this player has never joined.
	/// </summary>
	PlayerRecord Load( long steamId );

	void Save( PlayerRecord record );

	/// <summary>
	/// Hands out the next free character number. Numbers are never reused.
	/// </summary>
	int AllocateCharacterNumber();
}
