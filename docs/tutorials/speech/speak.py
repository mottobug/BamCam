#!/usr/bin/env python3
"""Speaks the captions of the tutorials with a fixed voice and keeps the sound files beside this script.

  python speak.py de             speaks what is missing or was changed, and deletes files no longer used
  python speak.py de --check     only lists them
  python speak.py de --again "a sentence"   speaks this sentence anew (another attempt)

Needs ffmpeg, and to speak also Python 3.10 or later with "pip install qwen-tts" (Qwen3-TTS, Apache 2.0; the model is
loaded on first use, about 4.5 GB). A file is named after the text it speaks: see speech_name and
MainWindow.SpeechFile in src/BamCam.App/Views/MainWindow.Demo.cs, which must agree.
The voices are made up: no real person was recorded. Listen to new files before using them, as such a model
sometimes swallows or adds a word.
"""
import argparse, hashlib, json, pathlib, re, subprocess, sys, tempfile

HERE = pathlib.Path(__file__).resolve().parent
MODEL = "Qwen/Qwen3-TTS-12Hz-1.7B-Base"
LANGUAGES = {"de": "German", "en": "English"}
# Even loudness, without the noise a stronger compressor would lift.
FILTER = "highpass=f=70,acompressor=threshold=-20dB:ratio=2:attack=10:release=200,alimiter=limit=0.9:level=false"


def speech_name(text):
    return hashlib.sha256(text.strip().encode("utf-8")).hexdigest()[:16] + ".opus"


def pick(argument, language):
    for part in argument.split("|"):
        if part.strip().startswith(language + ":"):
            return part.strip()[len(language) + 1:].strip()
    return None


def sentences(language):
    """What each caption speaks: the say line before it, else the caption itself."""
    found = []
    for script in sorted(HERE.parent.glob("*.demo")):
        say = None
        for line in script.read_text(encoding="utf-8").splitlines():
            step = re.match(r"\s*(say|caption)\s+(.*)", line)
            if not step:
                continue
            text = pick(step[2], language)
            if step[1] == "say":
                say = text
            else:
                if say or text:
                    found.append((script.stem, say or text))
                say = None
    return found


def speak(language, texts, first_seed):
    import numpy as np, soundfile as sf, torch
    from qwen_tts import Qwen3TTSModel

    device = "cuda" if torch.cuda.is_available() else "mps" if torch.backends.mps.is_available() else "cpu"
    model = Qwen3TTSModel.from_pretrained(MODEL, device_map=device, dtype=torch.float32 if device == "cpu" else torch.bfloat16)
    voice = json.loads((HERE / "voices" / f"{language}.json").read_text(encoding="utf-8"))["text"]

    def embedding(prompt):
        e = prompt[0].ref_spk_embedding.float().cpu().numpy().ravel()
        return e / np.linalg.norm(e)

    with tempfile.TemporaryDirectory() as folder:
        wav = str(pathlib.Path(folder) / "speech.wav")
        subprocess.run(["ffmpeg", "-loglevel", "error", "-y", "-i", str(HERE / "voices" / f"{language}.opus"), wav], check=True)
        prompt = model.create_voice_clone_prompt(ref_audio=wav, ref_text=voice)
        reference = embedding(prompt)
        for number, text in enumerate(texts, 1):
            best = None
            for seed in (first_seed, first_seed + 14, first_seed + 35):
                torch.manual_seed(seed)
                # At most about twice the usual length (12.5 tokens a second): now and then the model finds no end.
                sounds, rate = model.generate_voice_clone(text=text, language=LANGUAGES[language], voice_clone_prompt=prompt,
                                                          max_new_tokens=int(12.5 * (len(text) / 16 * 2 + 3)))
                x = sounds[0]
                loud = np.where(abs(x) > 0.012)[0]
                if not len(loud):
                    continue
                # Without the silence at both ends, all sentences equally loud.
                x = x[max(0, loud[0] - int(0.04 * rate)):loud[-1] + int(0.12 * rate)]
                x = x * (0.1 / np.sqrt((x ** 2).mean()))
                x = x * min(1, 0.95 / abs(x).max())
                sf.write(wav, x, rate, subtype="PCM_16")
                same = float(embedding(model.create_voice_clone_prompt(ref_audio=wav, x_vector_only_mode=True)) @ reference)
                pace = len(text) * rate / len(x)
                good = same > 0.984 and 12 < pace < 22.5
                if best is None or (good, same) > best[0]:
                    best = ((good, same), x, rate, pace)
                if good:
                    break
            if best is None:
                print(f"NO SOUND: {text}")
                continue
            (good, same), x, rate, pace = best
            sf.write(wav, x, rate, subtype="PCM_16")
            encode(wav, HERE / language / speech_name(text))
            print(f"{number}/{len(texts)} voice {same:.3f}, {pace:.1f} characters/s{'' if good else '  <- listen to it'}: {text}", flush=True)


def encode(wav, target):
    target.parent.mkdir(exist_ok=True)
    subprocess.run(["ffmpeg", "-loglevel", "error", "-nostdin", "-y", "-i", str(wav), "-af", FILTER, "-map_metadata", "-1", "-fflags", "+bitexact",
                    "-ac", "1", "-c:a", "libopus", "-b:a", "32k", "-application", "voip", str(target)], check=True)


def main():
    options = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    options.add_argument("language", choices=LANGUAGES)
    options.add_argument("--check", action="store_true", help="only list what is missing or no longer used")
    options.add_argument("--again", metavar="TEXT", help="speak this sentence anew")
    options.add_argument("--seed", type=int, default=7, help="another number gives another attempt")
    args = options.parse_args()

    wanted = {speech_name(text): text for _, text in sentences(args.language)}
    folder = HERE / args.language
    there = {f.name for f in folder.glob("*.opus")}
    if args.again:
        if speech_name(args.again) not in wanted:
            sys.exit("No tutorial speaks this sentence.")
        speak(args.language, [args.again.strip()], args.seed if args.seed != 7 else 8)
        return
    missing = [text for name, text in wanted.items() if name not in there]
    unused = sorted(there - wanted.keys())
    print(f"{args.language}: {len(wanted)} sentences, {len(missing)} missing, {len(unused)} files no longer used")
    if args.check:
        for text in missing:
            print("missing:", text)
        sys.exit(1 if missing or unused else 0)
    for name in unused:
        (folder / name).unlink()
    if missing:
        speak(args.language, missing, args.seed)


if __name__ == "__main__":
    main()
