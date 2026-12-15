namespace MilitaryRP;

/// <summary>
/// Military identity of a player: number, nick, unit, rank. Sits on the player GameObject.
/// The host owns these values (SyncFlags.FromHost) and they are synced to everyone, so a client
/// can never promote itself by changing them locally.
/// </summary>
[Title( "Soldier" ), Category( "Military RP" ), Icon( "military_tech" )]
public sealed class Soldier : Component
{
	[Sync( SyncFlags.FromHost )] public long SteamIdValue { get; set; }
	[Sync( SyncFlags.FromHost )] public int CharacterNumber { get; set; }
	[Sync( SyncFlags.FromHost )] public string Nick { get; set; }
	[Sync( SyncFlags.FromHost )] public string UnitId { get; set; }
	[Sync( SyncFlags.FromHost )] public string RankId { get; set; }
	[Sync( SyncFlags.FromHost )] public string ServiceId { get; set; }
	[Sync( SyncFlags.FromHost )] public string Duty { get; set; }
	[Sync( SyncFlags.FromHost )] public int CharacterLevel { get; set; }
	[Sync( SyncFlags.FromHost )] public int UnitLevel { get; set; }

	/// <summary>
	/// The persisted record. Only set on the host.
	/// </summary>
	public PlayerRecord Record { get; private set; }

	public UnitDefinition Unit => UnitCatalog.GetUnit( UnitId );
	public RankDefinition Rank => UnitCatalog.GetRank( Unit, RankId );
	public ServiceDefinition Service => Unit?.GetService( ServiceId );
	public int RankIndex => UnitCatalog.GetRankIndex( Unit, RankId );
	public bool IsOfficer => Rank?.IsOfficer ?? false;

	/// <summary>
	/// "0053"
	/// </summary>
	public string NumberText => CharacterNumber.ToString( "0000" );

	/// <summary>
	/// "501-й МСБ | Рядовой" or "ПБТ (Авиаэскадрилья) | Лейтенант"
	/// </summary>
	public string DisplayTitle
	{
		get
		{
			var unit = Unit?.ShortName ?? Unit?.Name ?? "—";
			if ( Service is not null ) unit += $" ({Service.Name})";
			return $"{unit} | {Rank?.Name ?? "—"}";
		}
	}

	public override string ToString() => $"{NumberText} {Nick} [{DisplayTitle}]";

	/// <summary>
	/// Host only: take values from the saved record and push them to clients.
	/// </summary>
	public void ApplyRecord( PlayerRecord record )
	{
		if ( !Networking.IsHost )
		{
			Log.Warning( "[MilitaryRP] ApplyRecord must run on the host" );
			return;
		}

		Record = record;
		SteamIdValue = record.SteamId;
		CharacterNumber = record.CharacterNumber;
		Nick = record.Nick;
		UnitId = record.UnitId;
		RankId = record.RankId;
		ServiceId = record.ServiceId;
		Duty = record.Duty;
		CharacterLevel = record.CharacterLevel;
		UnitLevel = record.GetUnitProgress( record.UnitId )?.Level ?? 1;
	}

	/// <summary>
	/// Moves the player. Runs on the owning client, because the owner controls the player's transform.
	/// </summary>
	[Rpc.Owner]
	public void TeleportTo( Vector3 position, Rotation rotation )
	{
		WorldPosition = position;
		WorldRotation = rotation;

		var body = GetComponent<Rigidbody>();
		if ( body.IsValid() ) body.Velocity = Vector3.Zero;

		Transform.ClearInterpolation();
	}

	public static IEnumerable<Soldier> All => Game.ActiveScene?.GetAllComponents<Soldier>() ?? Enumerable.Empty<Soldier>();

	public static Soldier FindByNumber( int number ) => All.FirstOrDefault( x => x.CharacterNumber == number );

	public static Soldier FindBySteamId( long steamId ) => All.FirstOrDefault( x => x.SteamIdValue == steamId );

	/// <summary>
	/// The client that controls this soldier.
	/// </summary>
	public Connection OwnerConnection => GameObject.Network.Owner;

	/// <summary>
	/// Matched by network owner rather than SteamId, so two editor test instances
	/// on the same Steam account are still told apart.
	/// </summary>
	public static Soldier FindByConnection( Connection connection )
	{
		if ( connection is null ) return null;
		return All.FirstOrDefault( x => x.OwnerConnection == connection );
	}

	/// <summary>
	/// The soldier controlled by this client.
	/// </summary>
	public static Soldier Local => FindByConnection( Connection.Local );
}
