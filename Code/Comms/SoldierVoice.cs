namespace MilitaryRP;

/// <summary>
/// The soldier's voice. The speaker sends it only to people nearby and, while he holds the radio key, to
/// everyone who hears his channel. Each listener plays it either from where the speaker stands or in the headset.
/// </summary>
[Title( "Soldier Voice" ), Category( "Military RP" ), Icon( "mic" )]
public sealed class SoldierVoice : Voice
{
	enum Reception { None, Nearby, Radio }

	const string RadioMixerName = "mrp_radio";

	static RadioSettings Config => CommsConfig.Current.Radio;

	SoldierRadio _radio;
	SoldierRadio Radio => _radio.IsValid() ? _radio : _radio = GetComponent<SoldierRadio>();

	Reception _reception = Reception.Nearby;

	/// <summary>
	/// Being heard right now on this machine.
	/// </summary>
	public bool IsSpeaking => LastPlayed < 0.4f;

	/// <summary>
	/// Heard in the headset rather than from where he stands.
	/// </summary>
	public bool IsRadio => _reception == Reception.Radio;

	protected override void OnStart()
	{
		Mode = ActivateMode.PushToTalk;
		Distance = Config.VoiceRadius;
		Falloff = new Curve( new Curve.Frame( 0f, 1f ), new Curve.Frame( 0.3f, 0.6f ), new Curve.Frame( 1f, 0f ) );

		// Lips move while he talks.
		var controller = GetComponent<PlayerController>();
		if ( controller.IsValid() ) Renderer = controller.Renderer;
	}

	// ---------- speaker ----------

	readonly HashSet<Connection> _excluded = new();
	RealTimeSince _sinceFilter = 100;
	bool _filterOnAir;

	/// <summary>
	/// Who doesn't get our voice: everybody but the people nearby and the listeners of the channel we're on.
	/// Asked for every packet, so the list is only rebuilt ten times a second.
	/// </summary>
	protected override IEnumerable<Connection> ExcludeFilter()
	{
		var radio = Radio;
		var onAir = radio.IsValid() && radio.OnAir;

		if ( _sinceFilter < 0.1f && _filterOnAir == onAir ) return _excluded;

		_sinceFilter = 0;
		_filterOnAir = onAir;
		_excluded.Clear();

		foreach ( var connection in Connection.All )
			_excluded.Add( connection );

		if ( !radio.IsValid() || !radio.CanSpeak ) return _excluded;

		foreach ( var other in SoldierRadio.All )
		{
			var connection = other.Soldier?.OwnerConnection;
			if ( connection is null || other == radio ) continue;

			if ( IsNear( other ) || (onAir && other.Hears( radio )) )
				_excluded.Remove( connection );
		}

		return _excluded;
	}

	// A little farther than the voice carries, so nobody is cut off on the edge.
	bool IsNear( SoldierRadio other ) => WorldPosition.Distance( other.WorldPosition ) <= Config.VoiceRadius * 1.1f;

	// ---------- listener ----------

	/// <summary>
	/// The host's word (muted, dead, unit, rank) is checked here again: a modified client can send his voice
	/// to everyone, but it won't be played.
	/// </summary>
	protected override bool ShouldHearVoice( Connection connection )
	{
		var reception = Receive();
		if ( reception == Reception.None ) return false;

		Apply( reception );
		return true;
	}

	/// <summary>
	/// While he talks people move and he may let go of the radio key: keep the playback right.
	/// </summary>
	public void UpdatePlayback()
	{
		if ( LastPlayed > 1f ) return;

		var reception = Receive();
		if ( reception != Reception.None ) Apply( reception );
	}

	Reception Receive()
	{
		var me = SoldierRadio.Local;
		var radio = Radio;
		if ( !me.IsValid() || !radio.IsValid() || !radio.CanSpeak ) return Reception.None;

		// Our own voice, only audible with mrp_voice_test.
		if ( me == radio ) return radio.OnAir ? Reception.Radio : Reception.Nearby;

		var distance = WorldPosition.Distance( me.WorldPosition );
		var near = IsNear( me );

		// The voice can arrive a moment before the "talking on the radio" flag: from far away it can only be the radio.
		if ( distance > Config.EarDistance && (radio.OnAir || !near) && radio.Works && me.Hears( radio ) )
			return Reception.Radio;

		return near ? Reception.Nearby : Reception.None;
	}

	void Apply( Reception reception )
	{
		_reception = reception;

		var radio = reception == Reception.Radio;
		WorldspacePlayback = !radio;
		Volume = radio ? SoldierRadio.Loudness : 1f;

		var mixer = radio && Config.Effect ? RadioMixer() : Sandbox.Audio.Mixer.Voice;
		if ( mixer is not null ) TargetMixer = mixer;
	}

	/// <summary>
	/// A child of the Voice mixer (so the player's voice volume still applies) that cuts lows and highs.
	/// Looked up by name every time: the engine rebuilds its mixers when settings reload.
	/// </summary>
	static Sandbox.Audio.Mixer RadioMixer()
	{
		var mixer = Sandbox.Audio.Mixer.FindMixerByName( RadioMixerName );
		if ( mixer is not null ) return mixer;

		var voice = Sandbox.Audio.Mixer.Voice;
		if ( voice is null ) return null;

		mixer = voice.AddChild();
		mixer.Name = RadioMixerName;
		mixer.AddProcessor( new Sandbox.Audio.HighPassProcessor { Frequency = 450f } );
		mixer.AddProcessor( new Sandbox.Audio.LowPassProcessor { Frequency = 3000f } );
		return mixer;
	}
}
