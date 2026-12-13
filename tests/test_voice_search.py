import numpy as np
import pytest

from voxloom import voice_search as voice


def voiced_parts(samples, _rate):
    edges = np.flatnonzero(np.diff(np.r_[False, samples != 0, False]))
    return list(zip(edges[::2], edges[1::2], strict=True))


def test_reference_is_excluded_across_channels_and_overlaps_are_suppressed(monkeypatch):
    rate = voice.RATE
    data = np.zeros((15 * rate, 2), np.float32)
    data[2 * rate : 5 * rate, 1] = 0.5
    data[8 * rate : 14 * rate, 0] = 0.5
    data[8 * rate : 14 * rate, 1] = -0.5
    monkeypatch.setattr(voice, "speech_intervals", voiced_parts)
    monkeypatch.setattr(
        voice, "load_encoder", lambda: lambda y: np.array([np.sign(y.mean())])
    )
    report = voice.search(data, rate, 2 * rate, 5 * rate)
    assert report["reference_channel"] == 1
    assert [(r["start"], r["end"], r["channel"]) for r in report["matches"]] == [
        (8 * rate, 11 * rate, 0),
        (11 * rate, 14 * rate, 0),
    ]
    assert voice.search(data, rate, 8 * rate, 14 * rate)["matches"][0]["channel"] == 1


def test_lower_scores_are_available_for_manual_review_only(monkeypatch):
    rate = voice.RATE
    data = np.zeros((8 * rate, 1), np.float32)
    data[: 3 * rate] = 0.25
    data[5 * rate :] = -0.25
    monkeypatch.setattr(voice, "speech_intervals", voiced_parts)
    monkeypatch.setattr(
        voice, "load_encoder", lambda: lambda y: np.array([np.sign(y.mean())])
    )
    report = voice.search(data, rate, 0, 3 * rate)
    assert report["matches"] == []
    assert report["alternatives"] == [
        {"start": 5 * rate, "end": 8 * rate, "channel": 0, "score": -1.0}
    ]


def test_short_silent_and_whole_file_reference(monkeypatch):
    rate = voice.RATE
    data = np.zeros((3 * rate, 1), np.float32)
    monkeypatch.setattr(voice, "speech_intervals", voiced_parts)
    with pytest.raises(ValueError, match="one second"):
        voice.search(data, rate, 0, rate - 1)
    with pytest.raises(ValueError, match="Too little speech"):
        voice.search(data, rate, 0, rate)
    data[:] = 0.2
    monkeypatch.setattr(voice, "load_encoder", lambda: lambda _: np.ones(1))
    assert voice.search(data, rate, 0, len(data))["matches"] == []
