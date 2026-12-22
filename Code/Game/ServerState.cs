namespace MilitaryRP;

/// <summary>
/// The one network object that holds what belongs to the whole server: the operation and the base's stock.
/// </summary>
public static class ServerState
{
	static GameObject _object;

	/// <summary>
	/// Host, every tick: creates it once the lobby is up.
	/// </summary>
	public static void Ensure()
	{
		if ( _object.IsValid() || !Networking.IsHost || !Networking.IsActive ) return;

		_object = new GameObject( true, "Server State" );
		_object.AddComponent<Operation>();
		_object.AddComponent<BaseSupplies>().LoadSave();
		_object.NetworkSpawn( true, null );
	}
}