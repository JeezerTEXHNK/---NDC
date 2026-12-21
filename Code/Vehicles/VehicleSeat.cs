namespace MilitaryRP;

/// <summary>
/// A seat of a <see cref="Vehicle"/>, on a child object of its prefab. The engine's chair seats the player
/// (parents him to the seat and switches his movement off); this adds roles, access and protection.
/// Players get in through the vehicle itself (E), which picks the seat.
/// </summary>
[Title( "Vehicle Seat" ), Category( "Military RP" ), Icon( "event_seat" )]
public sealed class VehicleSeat : BaseChair
{
	public const string DriverRole = "driver";
	public const string GunnerRole = "gunner";

	/// <summary>
	/// Tag on damage that reaches people through the vehicle.
	/// </summary>
	public const string OccupantTag = "vehicle_occupant";

	/// <summary>
	/// "driver", "gunner" or "passenger".
	/// </summary>
	[Property] public string Role { get; set; } = "passenger";

	/// <summary>
	/// Inside the armour: nothing hurts whoever sits here until the vehicle itself is destroyed.
	/// </summary>
	[Property] public bool Protected { get; set; }

	public bool IsDriver => Role == DriverRole;
	public bool IsGunner => Role == GunnerRole;

	public string RoleName => Role switch
	{
		DriverRole => Vehicle is { IsAircraft: true } ? "Пилот" : "Водитель",
		GunnerRole => Vehicle is { IsAircraft: true } ? "Стрелок" : "Наводчик",
		_ => "Пассажир"
	};

	public Vehicle Vehicle => GetComponentInParent<Vehicle>();

	public Soldier Occupant => GetOccupant()?.GetComponent<Soldier>();

	/// <summary>
	/// The seat a soldier sits in, or null.
	/// </summary>
	public static VehicleSeat Of( Soldier soldier ) => soldier.IsValid() ? soldier.GetComponentInParent<VehicleSeat>() : null;

	/// <summary>
	/// Null when the soldier may sit here, otherwise the reason.
	/// </summary>
	public string CheckEnter( Soldier soldier )
	{
		var vehicle = Vehicle;
		if ( !soldier.IsValid() || !vehicle.IsValid() || vehicle.IsWrecked ) return "Техника уничтожена";
		if ( soldier.GetComponent<SoldierHealth>() is { IsDead: true } ) return "Вы погибли";
		if ( soldier.IsRestrained ) return "Вы в наручниках или под арестом";
		if ( soldier.WorldPosition.Distance( vehicle.WorldPosition ) > 420f ) return "Слишком далеко";

		if ( (IsDriver || IsGunner) && !VehicleCatalog.IsCrew( soldier, vehicle.Definition ) )
			return "Управлять этой техникой может только её экипаж";

		return null;
	}

	/// <summary>
	/// Asked on the player's machine and again on the host.
	/// </summary>
	public override bool CanEnter( PlayerController player )
		=> base.CanEnter( player ) && CheckEnter( player.GetComponent<Soldier>() ) is null;

	/// <summary>
	/// Host: puts a player who already sits in this vehicle into this seat.
	/// </summary>
	public void Place( PlayerController player )
	{
		if ( !Networking.IsHost || !player.IsValid() ) return;

		var owner = player.Network.Owner ?? Connection.Host;
		player.GameObject.SetParent( SeatPosition ?? GameObject, true );

		using ( Rpc.FilterInclude( owner ) )
		{
			Sit( player );
		}
	}

	/// <summary>
	/// The vehicle decides what reaches the people inside, see <see cref="Vehicle"/>.
	/// </summary>
	public override void OnDamage( in DamageInfo damage )
	{
	}
}
