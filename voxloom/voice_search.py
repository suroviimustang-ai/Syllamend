"""Local query-by-example retrieval over speech on the active audio track."""

from functools import lru_cache

import numpy as np
from scipy.fft import rfft

from .audio import resample
from .i18n import tr
from .intelligibility import speech_intervals
from .model_downloads import catalog, matches, model_path

MODEL = "wespeaker-resnet34"
RATE = 16000
MIN_COSINE = 0.45
MAX_MATCHES = 20


@lru_cache(maxsize=1)
def mel_filters():
    # Kaldi triangular filters are linear on the mel scale, from 20 Hz to Nyquist.
    frequencies = np.arange(257) * RATE / 512
    mel = 1127 * np.log1p(frequencies / 700)
    edges = np.linspace(1127 * np.log1p(20 / 700), mel[-1], 82)
    left = (mel[:, None] - edges[:-2]) / np.diff(edges)[:-1]
    right = (edges[2:] - mel[:, None]) / np.diff(edges)[1:]
    return np.maximum(0, np.minimum(left, right)).astype(np.float32)


def filterbank(samples):
    """WeSpeaker inference features: 25 ms Hamming frames, 10 ms hop and CMN."""
    frames = np.lib.stride_tricks.sliding_window_view(samples, 400)[::160].copy()
    frames *= 32768
    frames -= frames.mean(axis=1, keepdims=True)
    frames[:, 1:] -= 0.97 * frames[:, :-1]
    frames[:, 0] *= 0.03
    frames *= np.hamming(400).astype(np.float32)
    power = np.abs(rfft(frames, n=512, axis=1)) ** 2
    energies = power @ mel_filters()
    features = np.log(np.maximum(energies, np.finfo(np.float32).eps))
    return features - features.mean(axis=0)


def load_encoder():
    import onnxruntime as ort

    spec = catalog()[MODEL]
    filename, expected = next(iter(spec["files"].items()))
    path = model_path(MODEL, spec) / filename
    if not matches(path, expected):
        raise ValueError(tr("Open Models and download or repair WeSpeaker ResNet34."))
    options = ort.SessionOptions()
    options.intra_op_num_threads = 2
    options.inter_op_num_threads = 1
    session = ort.InferenceSession(
        str(path), options, providers=["CPUExecutionProvider"]
    )

    def encode(samples):
        features = filterbank(samples)
        vector = session.run(["embs"], {"feats": features[None]})[0].ravel()
        return vector / max(np.linalg.norm(vector), 1e-8)

    return encode


def windows(start, end, rate):
    """Yield one- to three-second listening ranges, including the end of long turns."""
    if end - start < rate:
        return
    length = min(3 * rate, end - start)
    last = end - length
    for pos in range(start, last, length // 2):
        yield pos, pos + length
    yield last, end


def search(data, rate, start, end):
    if not (0 <= start < end <= len(data)) or end - start < rate:
        raise ValueError(tr("Select at least one second of speech from one speaker."))
    # In all-channel mode use the reference microphone with the most detected speech.
    # Energy breaks ties without downmixing microphones that may be out of phase.
    reference = []
    best = (0, 0.0)
    track_intervals = []
    for channel in range(data.shape[1]):
        clip = data[start:end, channel]
        detected = speech_intervals(data[:, channel], rate)
        track_intervals.append(detected)
        intervals = [
            (max(a, start), min(b, end)) for a, b in detected if a < end and start < b
        ]
        ranges = [w for a, b in intervals for w in windows(a, b, rate)]
        if ranges:
            rank = (sum(b - a for a, b in intervals), float(np.mean(clip**2)))
            if rank > best:
                best = rank
                reference = [(a, b, channel) for a, b in ranges]
    if not reference:
        raise ValueError(
            tr(
                "Too little speech in the reference. Select a clearer phrase from one speaker."
            )
        )

    encode = load_encoder()

    def embedding(a, b, ch):
        return encode(resample(data[a:b, ch], rate, RATE))

    indices = np.linspace(0, len(reference) - 1, min(12, len(reference)), dtype=int)
    query = np.mean([embedding(*reference[i]) for i in indices], axis=0)
    query /= max(np.linalg.norm(query), 1e-8)
    candidates = []
    for ch, detected in enumerate(track_intervals):
        for a, b in detected:
            # Split at both reference boundaries before generating overlapping windows.
            for left, right in ((a, min(b, start)), (max(a, end), b)):
                for first, last in windows(left, right, rate):
                    score = float(np.clip(embedding(first, last, ch) @ query, -1, 1))
                    candidates.append((score, first, last, ch))
    result = []
    for score, a, b, ch in sorted(candidates, key=lambda x: (-x[0], x[1], x[3])):
        if any(a < row["end"] and row["start"] < b for row in result):
            continue
        result.append(dict(start=a, end=b, channel=ch, score=score))
        if len(result) == MAX_MATCHES:
            break
    return {
        "matches": [row for row in result if row["score"] >= MIN_COSINE],
        "alternatives": [row for row in result if row["score"] < MIN_COSINE],
        "reference_channel": reference[0][2],
    }
