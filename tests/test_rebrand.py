import json

from PyQt6.QtCore import QSettings

from voxloom import APP_NAME, model_downloads, processing, ui_language


def test_import_previous_preferences_once_without_overwriting_new_values(
    tmp_path, monkeypatch
):
    previous = QSettings(str(tmp_path / "old.ini"), QSettings.Format.IniFormat)
    current = QSettings(str(tmp_path / "new.ini"), QSettings.Format.IniFormat)
    previous.setValue("ui_language", "ru")
    previous.setValue("folder", "old folder")
    current.setValue("folder", "current folder")
    profiles = {"VoxLoom Studio": previous, APP_NAME: current}
    monkeypatch.setattr(ui_language.C, "QSettings", lambda org, name: profiles[name])
    assert ui_language.application_settings().value("ui_language") == "ru"
    assert current.value("folder") == "current folder"
    current.setValue("ui_language", "en")
    assert ui_language.application_settings().value("ui_language") == "en"
    assert previous.value("ui_language") == "ru"


def test_new_and_existing_model_folders_remain_discoverable(tmp_path, monkeypatch):
    monkeypatch.delenv("SYLLAMEND_MODEL_HOME", raising=False)
    monkeypatch.delenv("VOXLOOM_MODEL_HOME", raising=False)
    monkeypatch.setenv("XDG_DATA_HOME", str(tmp_path))
    monkeypatch.setattr(processing.sys, "platform", "linux")
    monkeypatch.setattr(processing.sys, "frozen", True, raising=False)
    current = tmp_path / "syllamend" / "models"
    previous = tmp_path / "voxloom" / "models"
    assert processing.writable_models() == current
    revision = "revision-" + "0" * 32
    legacy_model = previous / "vosk-en" / revision
    legacy_model.mkdir(parents=True)
    (legacy_model.parent / "current.json").write_text(
        json.dumps({"revision": revision})
    )
    assert processing.writable_models() == previous
    current.mkdir(parents=True)
    assert processing.writable_models() == current
    assert model_downloads.model_path("vosk-en") == legacy_model
    monkeypatch.setenv("VOXLOOM_MODEL_HOME", str(previous))
    assert processing.model_roots() == (previous,)
    monkeypatch.setenv("SYLLAMEND_MODEL_HOME", str(current))
    assert processing.model_roots() == (current,)
