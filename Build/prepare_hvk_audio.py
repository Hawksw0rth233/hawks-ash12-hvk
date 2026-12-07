"""Package the ASh-12 attack loops and their release clips as native Unity audio assets."""
import argparse
import copy
import hashlib
import io
import struct
import re
import wave
from pathlib import Path

import numpy as np
import UnityPy
from UnityPy.streams import EndianBinaryReader

ROOT = Path(__file__).resolve().parents[1]
BANK = Path("E:/SPT 4.1.6/EscapeFromTarkov_Data/StreamingAssets/Windows/assets/content/audio/banks/ash12.bundle")
KEY = "hawks_ash12_fire_audio.bundle"
CAB = "CAB-" + hashlib.md5(KEY.encode()).hexdigest()
OUTPUT = ROOT / "Client/Audio" / KEY
RATE = 44100
BEATS = 16
RANGES = ((0, 0), (0, 1), (0, 2), (1, 0), (1, 1))


def frames(obj):
    with wave.open(io.BytesIO(next(iter(obj.read().samples.values())))) as clip:
        assert (clip.getframerate(), clip.getnchannels(), clip.getsampwidth()) == (RATE, 2, 2)
        return np.frombuffer(clip.readframes(clip.getnframes()), dtype="<i2").reshape(-1, 2).astype(float)


def split_report(body, tail, beat_frames):
    attack = body[:round(len(body) / BEATS)].copy()
    overlap = round(0.006 * RATE)
    blend = np.linspace(0, 1, overlap)[:, None]
    seam = attack[-overlap:] * (1 - blend) + tail[:overlap] * blend
    report = np.concatenate((attack[:-overlap], seam, tail[overlap:]))
    assert len(report) > beat_frames
    attack = report[:beat_frames].copy()
    edge = round(0.001 * RATE)
    fade = np.linspace(0, 1, edge)[:, None]
    attack[:edge] *= fade
    attack[-edge:] *= fade[::-1]
    release = report[beat_frames:].copy()
    release[:edge] *= fade
    return pcm(attack), pcm(release)


def pcm(samples):
    return np.clip(np.rint(samples), -32768, 32767).astype("<i2")


def stock_loop(body, rpm):
    """Keep each stock report, retiming its interval to the actual cyclic rate."""
    sections = []
    for beat in range(BEATS):
        source = body[round(beat * len(body) / BEATS):round((beat + 1) * len(body) / BEATS)]
        duration = round((beat + 1) * RATE * 60 / rpm) - round(beat * RATE * 60 / rpm)
        samples = np.arange(len(source))
        at = np.arange(duration) * len(source) / duration
        retimed = np.column_stack([np.interp(at, samples, channel) for channel in source.T])
        sections.append(pcm(retimed))
    return np.concatenate(sections)


def save_bundle(bank, tracks, output):
    bundle = next(iter(bank.files.values()))
    header, = (obj for obj in bank.objects if obj.type.name == "AssetBundle")
    serialized = header.assets_file
    donor = next(obj for obj in bank.objects if obj.type.name == "AudioClip")
    template = donor.read_typetree()
    payload = bytearray()
    objects = {header.path_id: header}
    preloads, assets = [], []
    for name, samples in tracks.items():
        clip = copy.copy(donor)
        clip.path_id = int.from_bytes(hashlib.sha256(name.encode()).digest()[:8], "little", signed=True)
        assert clip.path_id not in objects
        raw = samples.tobytes()
        raw += bytes(-len(raw) % 32)
        fsb = struct.pack("<4s6I32x", b"FSB5", 1, 1, 8, 0, len(raw), 2)
        fsb += struct.pack("<Q", (len(samples) << 34) | (1 << 5) | (8 << 1)) + raw
        data = copy.deepcopy(template)
        data.update(m_Name=name, m_LoadType=0, m_CompressionFormat=0,
                    m_Length=len(samples)/RATE, m_PreloadAudioData=True, m_LoadInBackground=False)
        data["m_Resource"] = dict(m_Source=f"archive:/{CAB}/{CAB}.resource",
                                  m_Offset=len(payload), m_Size=len(fsb))
        clip.save_typetree(data)
        objects[clip.path_id] = clip
        ref = dict(m_FileID=0, m_PathID=clip.path_id)
        assets.append((f"assets/ash12audio/{name}.audio", dict(preloadIndex=len(preloads), preloadSize=1, asset=ref)))
        preloads.append(ref)
        payload.extend(fsb)

    tree = header.read_typetree()
    tree.update(m_Name=KEY, m_AssetBundleName=KEY, m_Dependencies=[], m_Container=assets,
                m_PreloadTable=preloads, m_MainAsset=dict(preloadIndex=0, preloadSize=0,
                    asset=dict(m_FileID=0, m_PathID=0)))
    header.save_typetree(tree)
    serialized.objects = objects
    serialized.externals = []
    resource = EndianBinaryReader(bytes(payload))
    resource.flags = next(value.flags for key, value in bundle.files.items() if key.endswith(".resource"))
    bundle.files = {CAB: serialized, f"{CAB}.resource": resource}
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_bytes(bundle.save(packer="lz4"))
    readback = {obj.peek_name(): frames(obj) for obj in UnityPy.load(str(output)).objects if obj.type.name == "AudioClip"}
    assert tracks.keys() == readback.keys()
    assert all(np.array_equal(samples, readback[name]) for name, samples in tracks.items())
    print(f"Verified {len(readback)} decompression-on-load clips in {output.name}")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("output", nargs="?", type=Path, default=OUTPUT)
    args = parser.parse_args()
    source = (ROOT / "Client/HvkPlugin.cs").read_text(encoding="utf-8-sig")
    hvk_rate = int(re.search(r"HvkAutomaticRpm\s*=\s*(\d+)", source)[1])
    standard_rate = int(re.search(r"StandardAshAutomaticRpm\s*=\s*(\d+)", source)[1])
    hvk_beat = round(RATE * 60 / hvk_rate)
    assert hvk_beat * hvk_rate == RATE * 60

    bank = UnityPy.load(str(BANK))
    clips = {obj.path_id: obj for obj in bank.objects if obj.type.name == "AudioClip"}
    bank_names = {"ash12_main", "ash12_main_silenced", "ash12_tail", "ash12_tail_silenced"}
    banks = {}
    for obj in bank.objects:
        if obj.type.name == "MonoBehaviour" and obj.peek_name() in bank_names:
            data = obj.read_typetree()
            banks[data["m_Name"]] = data["Environments"]

    def clip_frames(name, environment, distance):
        clip_refs = banks[name][environment]["Clips"][distance]["Clips"]
        assert len(clip_refs) == 1 and clip_refs[0]["m_FileID"] == 0
        return frames(clips[clip_refs[0]["m_PathID"]])
    tracks = {}
    for silenced in (False, True):
        suffix = "_silenced" if silenced else ""
        for env, distance in RANGES:
            body = clip_frames("ash12_main" + suffix, env, distance)
            tail = clip_frames("ash12_tail" + suffix, env, distance)
            beat, release = split_report(body, tail, hvk_beat)
            assert np.max(np.abs(beat[:RATE // 100].astype(int))) > 800
            name = f"{int(silenced)}_{env}_{distance}"
            tracks[f"body_{hvk_rate}_{name}"] = np.tile(beat, (BEATS, 1))
            tracks[f"tail_{hvk_rate}_{name}"] = release
            tracks[f"body_{standard_rate}_{name}"] = stock_loop(body, standard_rate)
    save_bundle(bank, tracks, args.output)


if __name__ == "__main__":
    main()
