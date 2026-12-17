"""WAV などの音声から Spotify Basic Pitch でノートを推定し、manmos.json と同じ形式の JSON を書き出す。

WavToJsonWindow.cs から uv 経由で呼ばれる:
  uv run --no-project --python 3.11 --with "basic-pitch[onnx]" --with "setuptools<81" --with "numpy<2" \
      python -I -X utf8 wav2json.py <input> <output.json> --source <name> [--onset 0.5] [--frame 0.3] [--min-note-ms 127.7]
"""
import argparse
import json
import sys

parser = argparse.ArgumentParser()
parser.add_argument("input")
parser.add_argument("output")
parser.add_argument("--source", default=None)
parser.add_argument("--onset", type=float, default=0.5)
parser.add_argument("--frame", type=float, default=0.3)
parser.add_argument("--min-note-ms", type=float, default=127.7)
parser.add_argument("--min-hz", type=float, default=None)
parser.add_argument("--max-hz", type=float, default=None)
args = parser.parse_args()
sys.stdout.reconfigure(encoding="utf-8")
sys.stderr.reconfigure(encoding="utf-8")

print("[wav2json] Basic Pitch を読み込み中...", flush=True)
from basic_pitch import ICASSP_2022_MODEL_PATH  # noqa: E402
from basic_pitch.inference import predict  # noqa: E402

print("[wav2json] 音程を推定中...", flush=True)
_, midi, events = predict(
    args.input,
    ICASSP_2022_MODEL_PATH,
    onset_threshold=args.onset,
    frame_threshold=args.frame,
    minimum_note_length=args.min_note_ms,
    minimum_frequency=args.min_hz,
    maximum_frequency=args.max_hz,
)

NAMES = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"]


def note_name(p):
    return f"{NAMES[p % 12]}{p // 12 - 1}"


notes = []
for start, end, pitch, amp, _ in sorted(events, key=lambda e: (e[0], e[2])):
    pitch = int(pitch)
    notes.append({
        "start": round(float(start), 3),
        "end": round(float(end), 3),
        "duration": round(float(end - start), 3),
        "pitch": pitch,
        "name": note_name(pitch),
        "frequency_hz": round(440.0 * 2 ** ((pitch - 69) / 12), 2),
        "velocity": max(1, min(127, int(round(float(amp) * 127)))),
    })

pitches = [n["pitch"] for n in notes]
doc = {
    "source": args.source or args.input,
    "format_note": "Notes estimated from audio (WAV) with Spotify Basic Pitch. Times in seconds; pitch is MIDI note number (60 = C4).",
    "duration_seconds": round(max((n["end"] for n in notes), default=0.0), 3),
    "estimated_tempo_bpm": round(float(midi.estimate_tempo()), 1) if len(notes) > 1 else 0.0,
    "note_count": len(notes),
}
if notes:
    doc["pitch_range"] = {"lowest": note_name(min(pitches)), "highest": note_name(max(pitches))}
doc["notes"] = notes

with open(args.output, "w", encoding="utf-8", newline="\n") as f:
    json.dump(doc, f, ensure_ascii=False, indent=2)
    f.write("\n")

lo = doc.get("pitch_range", {}).get("lowest", "-")
hi = doc.get("pitch_range", {}).get("highest", "-")
print(f"[wav2json] 完了: {len(notes)} ノート, {lo}〜{hi}, {doc['duration_seconds']} 秒", flush=True)
sys.exit(0)
