namespace MilitaryRP;

/// <summary>
/// Fuel and shells from the base's stock, and the cargo of a supply truck.
/// </summary>
public sealed partial class Vehicle
{
	/// <summary>
	/// Supplies on board, up to <see cref="VehicleDefinition.Cargo"/>.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public float Cargo { get; set; }

	public int CargoShown => (int)MathF.Round( Cargo );

	/// <summary>
	/// 0..1: how much of its shells and rockets is still there.
	/// </summary>
	float ShellShare
	{
		get
		{
			var full = (Definition?.Gun?.Shells ?? 0) + (Definition?.Rockets?.Shells ?? 0);
			var left = (Definition?.Gun is null ? 0 : Shells) + (Definition?.Rockets is null ? 0 : Rockets);
			return full <= 0 ? 1f : Math.Clamp( (float)left / full, 0f, 1f );
		}
	}

	/// <summary>
	/// Host: a vehicle fresh from the garage, before it takes anything from the stock.
	/// </summary>
	public void EmptyTanks()
	{
		Fuel = 0;
		Shells = 0;
		ClipShells = 0;
		Rockets = 0;
	}

	/// <summary>
	/// Host: full health, no broken parts.
	/// </summary>
	public void Repair()
	{
		if ( !Networking.IsHost || Definition is not { } def || IsWrecked ) return;

		Health = def.Health;
		Broken = 0;
	}

	/// <summary>
	/// Host: fills the tank and the magazines with what the base has. Returns false when it wasn't enough.
	/// </summary>
	public bool Restock()
	{
		var def = Definition;
		if ( !Networking.IsHost || def is null || IsWrecked ) return true;

		var needFuel = Math.Max( 0f, def.Fuel - Fuel );
		var gotFuel = BaseSupplies.TakeFuel( needFuel );
		Fuel += gotFuel;
		var enough = gotFuel >= needFuel - 0.5f;

		var missing = 1f - ShellShare;
		if ( missing <= 0f ) return enough;

		var cost = def.AmmoCost * missing;
		var part = cost <= 0 ? 1f : BaseSupplies.TakeAmmo( cost ) / cost;

		if ( def.Gun is { } gun )
		{
			Shells = Math.Min( gun.Shells, Shells + (int)MathF.Round( (gun.Shells - Shells) * part ) );
			ClipShells = Math.Min( gun.ClipSize, Shells );
			GunReloading = false;
		}

		if ( def.Rockets is { } rockets )
			Rockets = Math.Min( rockets.Shells, Rockets + (int)MathF.Round( (rockets.Shells - Rockets) * part ) );

		return enough && part > 0.99f;
	}

	/// <summary>
	/// Host: what is left in a returned vehicle goes back to the stock.
	/// </summary>
	public void GiveBack()
	{
		if ( Definition is not { } def ) return;

		var armed = def.Gun is not null || def.Rockets is not null;
		BaseSupplies.Add( Fuel, armed ? def.AmmoCost * ShellShare : 0f );
		BaseSupplies.Deliver( Cargo );
		EmptyTanks();
		Cargo = 0;
	}

	// ---------- supply truck (host) ----------

	const float CargoStep = 0.5f;

	TimeSince _sinceCargo;
	float _unpaid;
	string _cargoMessage;

	void TickCargo( VehicleDefinition def, Soldier driver )
	{
		if ( _sinceCargo < CargoStep ) return;
		_sinceCargo = 0;

		var point = driver.IsValid() && Body.Velocity.Length < 30f ? SupplyPoint.At( WorldPosition ) : null;
		if ( point is null || !BaseSupplies.InUse )
		{
			Pay( driver );
			_cargoMessage = null;
			return;
		}

		var config = SupplyCatalog.Config;

		if ( point.Kind == SupplyPoint.PointKind.Load )
		{
			Tell( driver, Cargo >= def.Cargo ? "Грузовик загружен — везите на склад базы" : "Погрузка, стойте на месте..." );
			Cargo = Math.Min( def.Cargo, Cargo + config.LoadPerSecond * CargoStep );
			return;
		}

		if ( Cargo <= 0 )
		{
			Pay( driver );
			Tell( driver, "Груза нет: загрузитесь на тыловом складе" );
			return;
		}

		var delivered = BaseSupplies.Deliver( Math.Min( Cargo, config.UnloadPerSecond * CargoStep ) );
		if ( delivered <= 0 )
		{
			Pay( driver );
			Tell( driver, "Склад базы полон" );
			return;
		}

		Tell( driver, "Разгрузка, стойте на месте..." );
		Cargo = Math.Max( 0f, Cargo - delivered );
		_unpaid += delivered;
	}

	/// <summary>
	/// The same message once, not twice a second.
	/// </summary>
	void Tell( Soldier driver, string text )
	{
		if ( _cargoMessage == text ) return;
		_cargoMessage = text;
		Notify.Send( driver?.OwnerConnection, text );
	}

	void Pay( Soldier driver )
	{
		if ( _unpaid < 1f || !driver.IsValid() ) return;

		var hundreds = _unpaid / 100f;
		var whole = (int)MathF.Round( _unpaid );
		_unpaid = 0;

		var config = SupplyCatalog.Config;
		Progression.GiveXp( driver, (long)MathF.Round( config.XpPer100 * hundreds ), "за подвоз" );
		Progression.GiveMoney( driver, (long)MathF.Round( config.MoneyPer100 * hundreds ), "за подвоз" );
		DailyTasks.Count( driver, DailyTasks.Supply, whole );
		Log.Info( $"[MilitaryRP] {driver} привёз на базу: {whole}" );
	}
}