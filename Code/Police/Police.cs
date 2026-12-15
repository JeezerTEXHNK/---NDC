namespace MilitaryRP;

/// <summary>
/// Handcuffs and arrest. Host only.
///
/// Anyone who carries handcuffs (weapons.json decides who) can cuff a soldier: his weapons are lowered,
/// he can't shoot, take weapons or use equipment, and walks slowly. The military police then send a
/// cuffed soldier to the detention cell for a limited time; administration can arrest anyone.
/// An arrest is kept in the player's record, so leaving the server doesn't end it.
/// </summary>
public static class Police
{
	static CombatSettings Rules => WeaponCatalog.Combat;

	static RealTimeSince _sinceEscapeCheck;

	// ---------- handcuffs ----------

	public static bool Cuff( Soldier user, Soldier target )
	{
		var caller = user.OwnerConnection;

		if ( target == user ) return false;
		if ( target.GetComponent<SoldierHealth>() is { IsDead: true } ) return false;

		if ( target.IsArrested ) { Notify.Send( caller, $"{target.Nick} уже под арестом" ); return false; }
		if ( target.IsCuffed ) { Notify.Send( caller, $"{target.Nick} уже в наручниках (ПКМ — снять)" ); return false; }

		if ( AdminSystem.Level( target.OwnerConnection ) > 0 && !AdminSystem.Outranks( caller, target.OwnerConnection ) )
		{
			Notify.Send( caller, "Нельзя надеть наручники на администрацию" );
			return false;
		}

		target.IsCuffed = true;
		target.GetComponent<BaseInventoryComponent>()?.ForceHolster();

		Notify.Send( caller, $"Вы надели наручники: {target.Nick}" );
		Notify.Send( target.OwnerConnection, $"{user.Nick} надел на вас наручники" );
		Log.Info( $"[MilitaryRP] {user} надел наручники на {target}" );
		return true;
	}

	public static bool Uncuff( Soldier user, Soldier target )
	{
		var caller = user?.OwnerConnection;

		if ( !target.IsCuffed )
		{
			Notify.Send( caller, $"{target.Nick} не в наручниках" );
			return false;
		}

		target.IsCuffed = false;

		Notify.Send( caller, $"Вы сняли наручники: {target.Nick}" );
		if ( target.OwnerConnection != caller )
			Notify.Send( target.OwnerConnection, "С вас сняли наручники" );

		Log.Info( $"[MilitaryRP] {user?.ToString() ?? "администрация"} снял наручники с {target}" );
		return true;
	}

	// ---------- arrest ----------

	/// <summary>
	/// Null when <paramref name="caller"/> may arrest <paramref name="target"/> for this long, otherwise the reason.
	/// </summary>
	public static string CheckArrest( Connection caller, Soldier target, int seconds )
	{
		if ( seconds <= 0 ) return "Укажите срок в секундах";
		if ( Jail.Find() is null ) return "На карте нет изолятора (компонент Jail)";

		if ( AdminSystem.IsEventMaster( caller ) )
		{
			if ( !AdminSystem.Outranks( caller, target.OwnerConnection ) ) return "Нельзя применить к старшей администрации";
			return null;
		}

		var officer = Soldier.FindByConnection( caller );
		if ( officer is null || !officer.IsPolice ) return "Арестовывать может военная полиция и администрация";
		if ( officer == target ) return "Нельзя арестовать самого себя";
		if ( !target.IsCuffed ) return "Сначала наденьте наручники";
		if ( officer.WorldPosition.Distance( target.WorldPosition ) > 400f ) return "Задержанный должен быть рядом";
		if ( seconds > Rules.PoliceMaxArrestSeconds ) return $"Военная полиция — не дольше {Rules.PoliceMaxArrestSeconds} с";
		return null;
	}

	public static void Arrest( Soldier target, int seconds, string reason, string by )
	{
		var record = target?.Record;
		if ( !Networking.IsHost || record is null ) return;

		record.ArrestSecondsLeft = seconds;
		record.ArrestReason = string.IsNullOrWhiteSpace( reason ) ? "не указана" : reason.Trim();

		PutInCell( target );
		GameManager.Instance?.SaveSoldier( target );

		Notify.Send( target.OwnerConnection, $"Вы арестованы на {FormatTime( seconds )} ({by}). Причина: {record.ArrestReason}" );
		Log.Info( $"[MilitaryRP] {by} арестовал {target} на {seconds} с: {record.ArrestReason}" );
	}

	/// <summary>
	/// "45 с", "12 мин 30 с", "2 ч 5 мин"
	/// </summary>
	public static string FormatTime( int seconds )
	{
		if ( seconds < 60 ) return $"{seconds} с";
		if ( seconds < 3600 ) return seconds % 60 == 0 ? $"{seconds / 60} мин" : $"{seconds / 60} мин {seconds % 60} с";
		return $"{seconds / 3600} ч {seconds / 60 % 60} мин";
	}

	/// <summary>
	/// Puts an arrested soldier (record says so) into the cell: no cuffs, no weapons, alive.
	/// Used on arrest, on spawn and on respawn.
	/// </summary>
	public static void PutInCell( Soldier target )
	{
		var record = target?.Record;
		var jail = Jail.Find();
		if ( record is null || record.ArrestSecondsLeft <= 0 || jail is null ) return;

		target.IsCuffed = false;
		target.ArrestReason = record.ArrestReason;
		target.ArrestSecondsLeft = (int)MathF.Ceiling( record.ArrestSecondsLeft );

		Loadout.StripAll( target );

		var point = jail.RandomPoint();
		target.TeleportTo( point.Position, point.Rotation );

		var health = target.GetComponent<SoldierHealth>();
		if ( health is { IsDead: true } ) health.Revive();
	}

	/// <summary>
	/// Ends the arrest: back to a spawn point with the usual kit.
	/// </summary>
	public static void Release( Soldier target, string by )
	{
		var record = target?.Record;
		if ( !Networking.IsHost || record is null ) return;

		record.ArrestSecondsLeft = 0;
		record.ArrestReason = null;
		target.ArrestSecondsLeft = 0;
		target.ArrestReason = null;
		target.IsCuffed = false;

		GameManager.Instance?.Respawn( target );
		GameManager.Instance?.SaveSoldier( target );

		Notify.Send( target.OwnerConnection, by is null ? "Срок ареста истёк, вы свободны" : $"Вы освобождены ({by})" );
		Log.Info( $"[MilitaryRP] {target} освобождён из-под ареста{(by is null ? " (срок истёк)" : $" ({by})")}" );
	}

	/// <summary>
	/// Called every fixed update on the host: counts down arrests and returns escapees.
	/// </summary>
	public static void Tick()
	{
		if ( !Networking.IsHost ) return;

		var checkEscape = _sinceEscapeCheck > 1f;
		if ( checkEscape ) _sinceEscapeCheck = 0;

		var jail = Jail.Find();

		foreach ( var soldier in Soldier.All.ToArray() )
		{
			var record = soldier.Record;
			if ( record is null || record.ArrestSecondsLeft <= 0 ) continue;

			record.ArrestSecondsLeft -= Time.Delta;
			if ( record.ArrestSecondsLeft <= 0 )
			{
				Release( soldier, null );
				continue;
			}

			var shown = (int)MathF.Ceiling( record.ArrestSecondsLeft );
			if ( soldier.ArrestSecondsLeft != shown ) soldier.ArrestSecondsLeft = shown;

			if ( checkEscape && jail is not null && !jail.Contains( soldier.WorldPosition )
				&& soldier.GetComponent<SoldierHealth>() is not { IsDead: true } )
			{
				var point = jail.RandomPoint();
				soldier.TeleportTo( point.Position, point.Rotation );
			}
		}
	}
}
