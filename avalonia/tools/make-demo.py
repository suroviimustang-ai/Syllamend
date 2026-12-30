"""Generate a demo and the quiet-channel regression case from our synthetic speech."""

from pathlib import Path

import numpy as np
import soundfile as sf
from scipy import signal

root = Path(__file__).resolve().parents[1]
demo = root / "demo"
demo.mkdir(exist_ok=True)
speech, rate = sf.read(root.parent / "artifacts/speech_fixture.wav")
rng = np.random.default_rng(54209)
noise = rng.normal(size=len(speech))
fan = signal.sosfilt(
    signal.butter(2, [100, 1700], btype="bandpass", fs=rate, output="sos"), noise
)


def scale(samples, db):
    return samples * (10 ** (db / 20) / np.sqrt(np.mean(samples**2)))


stereo = np.column_stack((scale(fan, -20), scale(speech, -32)))
sf.write(demo / "Stereo test.wav", stereo, rate, subtype="PCM_24")
t = np.arange(len(speech)) / rate
noisy = (
    scale(speech, -23)
    + scale(fan, -27)
    + scale(noise, -35)
    + 0.024 * np.sin(2 * np.pi * 100 * t)
)
sf.write(demo / "Voice in noise.wav", noisy, rate, subtype="PCM_24")
