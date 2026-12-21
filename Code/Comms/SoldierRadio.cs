namespace MilitaryRP;

/// <summary>
/// The soldier's radio: which channel it is on and whether he is talking on it right now.
/// The owner decides (keys G and H, radial menu), everyone else reads it: the speaker to pick who gets
/// his voice, the listener to tell the headset from a voice nearby. The sound itself is <see cref="SoldierVoice"/>.
/// </summary>
[Title( "Soldier Radio" ), Category( "Military RP" ), Icon( "radio" )]
public sealed class SoldierRadio : Component
{
	const string TalkAction = "Radio";
	const string ChannelAction = "RadioChannel";
	const string VoiceAction = "Voice";

	const string ClickOn = "sounds/radio/mrp_radio_on.sound";
	const string ClickOff = "sounds/radio/mrp_radio_off.sound";

	/// <summary>
	/// The last words still travel for a moment after the key is released.
	/// </summary>
	const float TailSeconds = 0.4f;

	static RadioSettings Config => CommsConfig.Current.Radio;

	/// <summary>
	/// This player's own radio loudness: mrp_radio_volume 0.5
	/// </summary>
	[ConVar( "mrp_radio_volume", ConVarFlags.Saved )]
	public static float PersonalVolume { get; set; } = 1f;

	/// <summary>
	/// Selected channel id. Empty, or a channel he has lost access to, means his unit's channel.
	/// </summary>
	[Sync] public string ChannelId { get; set; }
	[Sync] public bool IsOn { get; set; } = true;
	[Sync] public bool Transmitting { get; set; }

	/// <summary>
	/// Microphone taken away by the staff (mrp_mute), radio and voice nearby alike.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public bool VoiceMuted { get; set; }

	Soldier _soldier;
	SoldierHealth _health;
	SoldierVoice _voice;

	public Soldier Soldier => _soldier.IsValid() ? _soldier : _soldier = GetComponent<Soldier>();
	public SoldierVoice Voice => _voice.IsValid() ? _voice : _voice = GetComponent<SoldierVoice>();

	public bool IsDead
	{
		get
		{
			if ( !_health.IsValid() ) _health = GetComponent<SoldierHealth>();
			return _health.IsValid() && _health.IsDead;
		}
	}

	public static IEnumerable<SoldierRadio> All => Game.ActiveScene?.GetAllComponents<SoldierRadio>() ?? Enumerable.Empty<SoldierRadio>();

	static SoldierRadio _local;

	/// <summary>
	/// The radio of this client's soldier.
	/// </summary>
	public static SoldierRadio Local
	{
		get
		{
			if ( !_local.IsValid() ) _local = Soldier.Local?.GetComponent<SoldierRadio>();
			return _local;
		}
	}

	// ---------- channels ----------

	/// <summary>
	/// Channels he can switch to.
	/// </summary>
	public IEnumerable<RadioChannel> Available => Config.Channels.Where( x => x.CanSpeak( Soldier ) );

	public RadioChannel Current
	{
		get
		{
			RadioChannel first = null;
			RadioChannel unit = null;

			foreach ( var channel in Config.Channels )
			{
				if ( !channel.CanSpeak( Soldier ) ) continue;
				if ( channel.Id == ChannelId ) return channel;

				first ??= channel;
				if ( channel.PerUnit ) unit ??= channel;
			}

			return unit ?? first;
		}
	}

	/// <summary>
	/// The radio is on and nothing keeps him from using it.
	/// </summary>
	public bool Works => IsOn && !IsDead && Soldier is { IsRestrained: false, IsBot: false };

	public bool CanSpeak => !VoiceMuted && !IsDead;

	RealTimeSince _sinceTransmit = 100;

	/// <summary>
	/// Talking on the radio, including the tail after the key is released.
	/// </summary>
	public bool OnAir => Transmitting || _sinceTransmit < TailSeconds;

	/// <summary>
	/// Does this soldier hear what <paramref name="speaker"/> says on the radio?
	/// </summary>
	public bool Hears( SoldierRadio speaker )
	{
		if ( !Works || !speaker.IsValid() || !speaker.Soldier.IsValid() ) return false;

		var channel = speaker.Current;
		if ( channel is null || channel.KeyFor( Soldier ) != channel.KeyFor( speaker.Soldier ) ) return false;

		return channel.AlwaysHears( Soldier ) || Current == channel;
	}

	/// <summary>
	/// Why he can't talk on the radio now, or null when he can.
	/// </summary>
	public string Refusal( bool voice )
	{
		if ( IsDead ) return "Рация недоступна, пока вы не возродитесь";
		if ( Soldier is { IsArrested: true } ) return "В изоляторе рации нет";
		if ( Soldier is { IsCuffed: true } ) return "В наручниках рацией не воспользоваться";
		if ( !IsOn ) return "Рация выключена: Q → Рация → Включить";
		if ( voice && VoiceMuted ) return "Администрация отключила вам микрофон";
		if ( Current is null ) return "Для вас нет ни одного канала рации";
		return null;
	}

	// ---------- owner: choosing ----------

	public void Select( string channelId )
	{
		if ( IsProxy ) return;

		IsOn = true;
		ChannelId = channelId;
		Announce();
	}

	public void Toggle()
	{
		if ( IsProxy ) return;

		IsOn = !IsOn;
		if ( IsOn ) Announce();
		else Notify.Local( "Рация выключена" );
	}

	void Cycle()
	{
		var channels = Available.ToList();
		if ( channels.Count == 0 ) return;

		var index = channels.IndexOf( Current );
		Select( channels[(index + 1) % channels.Count].Id );
	}

	void Announce()
	{
		var channel = Current;
		if ( channel is not null ) Notify.Local( $"Рация: {channel.TitleFor( Soldier )}, {channel.FrequencyFor( Soldier )} МГц" );
	}

	// ---------- update ----------

	RealTimeSince _sinceMuteCheck = 100;
	bool _wasTransmitting;

	protected override void OnUpdate()
	{
		if ( Networking.IsHost && _sinceMuteCheck > 1f && Soldier.IsValid() )
		{
			_sinceMuteCheck = 0;
			VoiceMuted = VoiceMutes.IsMuted( Soldier.SteamIdValue );
		}

		if ( Application.IsHeadless || !Soldier.IsValid() || Soldier.IsBot ) return;

		if ( !IsProxy ) UpdateKeys();

		if ( Transmitting != _wasTransmitting )
		{
			_wasTransmitting = Transmitting;
			if ( !Transmitting ) _sinceTransmit = 0;
			Click( Transmitting );
		}

		Voice?.UpdatePlayback();
	}

	void UpdateKeys()
	{
		if ( Input.Pressed( ChannelAction ) && !GameMenus.AnyOpen ) Cycle();

		if ( Input.Pressed( TalkAction ) && Refusal( voice: true ) is { } reason ) Notify.Local( reason );

		var talk = Input.Down( TalkAction ) && Refusal( voice: true ) is null;
		if ( Transmitting != talk ) Transmitting = talk;

		// The engine opens the microphone while this key is held.
		if ( Voice.IsValid() ) Voice.PushToTalkInput = talk ? TalkAction : VoiceAction;
	}

	/// <summary>
	/// The squelch click at both ends of a transmission: for the speaker and for whoever hears him in the headset.
	/// </summary>
	void Click( bool on )
	{
		var me = Local;
		if ( !me.IsValid() ) return;

		if ( me != this )
		{
			if ( !CanSpeak || !me.Hears( this ) ) return;
			if ( WorldPosition.Distance( me.WorldPosition ) <= Config.EarDistance ) return;
		}

		var sound = Sound.Play( on ? ClickOn : ClickOff );
		if ( sound.IsValid() ) sound.Volume *= Loudness;
	}

	public static float Loudness => Math.Clamp( Config.Volume, 0f, 1f ) * Math.Clamp( PersonalVolume, 0f, 1f );

	/// <summary>
	/// mrp_voice_test — hear your own microphone (V as a voice, G as the radio); again to turn it off.
	/// </summary>
	[ConCmd( "mrp_voice_test" )]
	public static void VoiceTest()
	{
		var voice = Local?.Voice;
		if ( !voice.IsValid() ) return;

		voice.Loopback = !voice.Loopback;
		Notify.Local( voice.Loopback
			? "Проверка голоса: вы слышите себя. V — обычный голос, G — рация. Ещё раз mrp_voice_test — выключить"
			: "Проверка голоса выключена" );
	}
}

/// <summary>
/// Host: players whose microphone is taken away (mrp_mute), by SteamID, until when. Survives a reconnect.
/// </summary>
public static class VoiceMutes
{
	static readonly Dictionary<long, RealTimeUntil> _muted = new();

	public static void Set( long steamId, float seconds )
	{
		if ( seconds <= 0 ) _muted.Remove( steamId );
		else _muted[steamId] = seconds;
	}

	public static bool IsMuted( long steamId ) => _muted.TryGetValue( steamId, out var until ) && until > 0;
}
