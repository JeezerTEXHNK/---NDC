namespace MilitaryRP;

public enum BodyPart
{
	Torso,
	Head,
	Arms,
	Legs,
}

/// <summary>
/// Where a bullet hit. The model's hitboxes tag the damage ("head", and on most models
/// "arm" / "leg" style names); when a hitbox carries no such tag, the hit height decides.
/// </summary>
public static class BodyParts
{
	public static readonly BodyPart[] All = { BodyPart.Head, BodyPart.Torso, BodyPart.Arms, BodyPart.Legs };

	public static string Name( BodyPart part ) => part switch
	{
		BodyPart.Head => "голова",
		BodyPart.Arms => "руки",
		BodyPart.Legs => "ноги",
		_ => "торс"
	};

	/// <summary>
	/// "в голову", for the death screen.
	/// </summary>
	public static string Where( BodyPart part ) => part switch
	{
		BodyPart.Head => "в голову",
		BodyPart.Arms => "в руку",
		BodyPart.Legs => "в ногу",
		_ => "в торс"
	};

	public static BodyPart Classify( DamageInfo damage, GameObject victim )
	{
		var tags = damage.Tags;
		if ( tags is not null )
		{
			if ( tags.Has( "head" ) ) return BodyPart.Head;

			foreach ( var tag in tags.TryGetAll() )
			{
				var t = tag.ToLowerInvariant();
				if ( t.Contains( "head" ) || t.Contains( "neck" ) ) return BodyPart.Head;
				if ( t.Contains( "arm" ) || t.Contains( "hand" ) ) return BodyPart.Arms;
				if ( t.Contains( "leg" ) || t.Contains( "foot" ) || t.Contains( "thigh" ) || t.Contains( "calf" ) ) return BodyPart.Legs;
				if ( t.Contains( "chest" ) || t.Contains( "stomach" ) || t.Contains( "spine" ) || t.Contains( "pelvis" ) ) return BodyPart.Torso;
			}
		}

		// No telling tag: by height above the feet (a standing soldier is about 72 units tall).
		if ( !victim.IsValid() || damage.Position == Vector3.Zero ) return BodyPart.Torso;

		var height = damage.Position.z - victim.WorldPosition.z;
		if ( height > 62f ) return BodyPart.Head;
		if ( height < 32f ) return BodyPart.Legs;
		return BodyPart.Torso;
	}
}
