namespace MilitaryRP;

/// <summary>
/// Short messages from the host to one player: printed in his console and shown on his HUD for a few seconds.
/// </summary>
public static class Notify
{
	const float ShowSeconds = 6f;
	const int MaxShown = 5;

	sealed record Entry( string Text, RealTimeSince Age );

	static readonly List<Entry> _entries = new();

	/// <summary>
	/// Changes whenever a message is added, so the HUD knows to redraw.
	/// </summary>
	public static int Version { get; private set; }

	/// <summary>
	/// Messages still on screen, oldest first.
	/// </summary>
	public static IEnumerable<string> Recent
	{
		get
		{
			if ( _entries.RemoveAll( x => x.Age > ShowSeconds ) > 0 ) Version++;
			return _entries.TakeLast( MaxShown ).Select( x => x.Text );
		}
	}

	/// <summary>
	/// Host → one client.
	/// </summary>
	public static void Send( Connection to, string text )
	{
		if ( to is null || string.IsNullOrEmpty( text ) ) return;

		using ( Rpc.FilterInclude( to ) )
		{
			Receive( text );
		}
	}

	/// <summary>
	/// Shows a message on this machine only (client-side hints).
	/// </summary>
	public static void Local( string text )
	{
		if ( string.IsNullOrEmpty( text ) ) return;
		_entries.Add( new Entry( text, 0 ) );
		Version++;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Receive( string text )
	{
		Log.Info( $"[MilitaryRP] {text}" );
		_entries.Add( new Entry( text, 0 ) );
		Version++;
	}
}
