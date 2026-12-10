using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EFT;
using UnityEngine;

namespace Hawks.Ash12Hvk;

internal sealed class HvkFireAudio : MonoBehaviour
{
    private const int BeatsPerLoop = 16;
    private const int TracksPerBank = 5;
    private static readonly Dictionary<int, (AudioClip[] Body, AudioClip[]? Tail)> Profiles = new();
    private static AssetBundle? _bundle;
    private static readonly (int Environment, int Distance)[] Ranges =
    {
        ((int)EnvironmentType.Outdoor, 0), ((int)EnvironmentType.Outdoor, 1), ((int)EnvironmentType.Outdoor, 2),
        ((int)EnvironmentType.Indoor, 0), ((int)EnvironmentType.Indoor, 1),
    };

    private WeaponSoundPlayer? _player;
    private SoundBank? _originalBody;
    private SoundBank? _originalSilenced;
    private SoundBank? _body;
    private SoundBank? _silenced;
    private SoundBank? _originalTail;
    private SoundBank? _originalSilencedTail;
    private SoundBank? _tail;
    private SoundBank? _silencedTail;
    private int _rpm;

    internal static void Load(string folder, int hvkRpm)
    {
        _bundle = AssetBundle.LoadFromFile(Path.Combine(folder, "hawks_ash12_fire_audio.bundle"));
        if (_bundle == null)
            throw new InvalidDataException("The ASh-12 firing audio bundle could not be loaded.");

        var clips = _bundle.LoadAllAssets<AudioClip>().ToDictionary(clip => clip.name);
        Profiles.Add(hvkRpm, (ReadTracks(clips, "body", hvkRpm), ReadTracks(clips, "tail", hvkRpm)));
    }

    private static AudioClip[] ReadTracks(Dictionary<string, AudioClip> clips, string kind, int rpm)
    {
        var result = new AudioClip[TracksPerBank * 2];
        for (int suppressed = 0; suppressed < 2; suppressed++)
        {
            for (int track = 0; track < Ranges.Length; track++)
            {
                var range = Ranges[track];
                string name = $"{kind}_{rpm}_{suppressed}_{range.Environment}_{range.Distance}";
                if (!clips.TryGetValue(name, out var clip) || clip.channels != 2 ||
                    clip.loadState == AudioDataLoadState.Failed ||
                    (kind == "body" && Math.Abs(clip.samples - clip.frequency * 60.0 * BeatsPerLoop / rpm) > 1.0))
                    throw new InvalidDataException($"Invalid ASh-12 firing track {name}.");
                result[suppressed * TracksPerBank + track] = clip;
            }
        }
        return result;
    }

    internal static void Unload()
    {
        Profiles.Clear();
        if (_bundle != null)
            _bundle.Unload(true);
        _bundle = null;
    }

    internal static void Apply(WeaponSoundPlayer player, int rpm)
    {
        if (player == null || player.Body == null)
            return;

        var audio = player.GetComponent<HvkFireAudio>();
        if (!Profiles.TryGetValue(rpm, out var profile))
        {
            if (audio != null)
                audio.RestoreBanks();
            return;
        }

        if (audio == null)
            audio = player.gameObject.AddComponent<HvkFireAudio>();
        audio.SetBanks(player, rpm, profile.Body, profile.Tail);
    }

    private void SetBanks(WeaponSoundPlayer player, int rpm, AudioClip[] clips, AudioClip[]? tails)
    {
        if (_rpm == rpm && _body != null && _silenced != null &&
            player.Body == _body && player.BodySilenced == _silenced)
            return;

        RestoreBanks();
        _player = player;
        _originalBody = player.Body;
        _originalSilenced = player.BodySilenced;
        if (_originalBody == null)
            return;

        _body = CreateBank(_originalBody, rpm, clips, 0);
        _silenced = CreateBank(_originalSilenced != null ? _originalSilenced : _originalBody, rpm, clips,
            TracksPerBank);
        _rpm = rpm;
        player.Body = _body;
        player.BodySilenced = _silenced;
        if (tails != null)
        {
            _originalTail = player.Tail;
            _originalSilencedTail = player.TailSilenced;
            _tail = CreateBank(_originalTail != null ? _originalTail : _originalBody, rpm, tails, 0);
            _silencedTail = CreateBank(_originalSilencedTail != null ? _originalSilencedTail : _originalBody,
                rpm, tails, TracksPerBank);
            player.Tail = _tail;
            player.TailSilenced = _silencedTail;
        }
        player.IsSilenced = player.IsSilenced;
    }

    private static SoundBank CreateBank(SoundBank original, int rpm, AudioClip[] clips, int start)
    {
        var bank = Instantiate(original);
        bank.name = $"{original.name} at {rpm} RPM";
        bank.ClipLength = clips[start].length;
        bank.CustomLength = bank.ClipLength;

        SetClips(bank, EnvironmentType.Outdoor, clips, start, 3);
        SetClips(bank, EnvironmentType.Indoor, clips, start + 3, 2);
        return bank;
    }

    private static void SetClips(SoundBank bank, EnvironmentType environment, AudioClip[] clips, int start, int count)
    {
        var ranges = bank.Environments[(int)environment].Clips;
        for (int i = 0; i < count && i < ranges.Length; i++)
            if (ranges[i].Clips is { Length: > 0 })
                ranges[i].Clips = new[] { clips[start + i] };
    }

    internal static void Restore(WeaponSoundPlayer player)
    {
        if (player != null && player.TryGetComponent<HvkFireAudio>(out var audio))
            audio.RestoreBanks();
    }

    private void RestoreBanks()
    {
        if (_player != null)
        {
            bool restored = false;
            if (_body != null && _player.Body == _body)
            {
                _player.Body = _originalBody;
                restored = true;
            }
            if (_silenced != null && _player.BodySilenced == _silenced)
            {
                _player.BodySilenced = _originalSilenced;
                restored = true;
            }
            if (_tail != null && _player.Tail == _tail)
                _player.Tail = _originalTail;
            if (_silencedTail != null && _player.TailSilenced == _silencedTail)
                _player.TailSilenced = _originalSilencedTail;
            if (restored && _player.Body != null)
                _player.IsSilenced = _player.IsSilenced;
        }
        if (_body != null)
            Destroy(_body);
        if (_silenced != null)
            Destroy(_silenced);
        if (_tail != null)
            Destroy(_tail);
        if (_silencedTail != null)
            Destroy(_silencedTail);
        _tail = null;
        _silencedTail = null;
        _originalTail = null;
        _originalSilencedTail = null;
        _body = null;
        _silenced = null;
        _originalBody = null;
        _originalSilenced = null;
        _player = null;
        _rpm = 0;
    }

    private void OnDisable() => RestoreBanks();
}
