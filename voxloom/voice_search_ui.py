"""Audition search hits without changing the reference or speech annotations."""

from PyQt6 import QtCore as C
from PyQt6 import QtWidgets as W

from .i18n import tr
from .model_downloads import ready
from .model_manager import show_model_manager
from .voice_search import MODEL


def start_voice_search(window):
    if window.job or window.source is None or not window.selection:
        return
    start, end = window.processing_range()
    if end - start < window.rate:
        window.error(tr("Select at least one second of speech from one speaker."))
        return
    if not ready(MODEL):
        show_model_manager(window, MODEL)
        return
    data = window.selected_audio()
    first_channel = window.channel.currentData() or 1

    def completed(response, _):
        show_matches(window, data, first_channel, start, end, response)

    window.run_job(
        {"action": "voice_search", "rate": window.rate, "start": start, "end": end},
        tr("Searching the track for similar voices…"),
        completed,
        data,
    )


def show_matches(window, data, first_channel, start, end, response):
    matches = response["matches"]
    alternatives = response.get("alternatives", [])
    rows = matches + alternatives
    rate = window.rate
    dialog = W.QDialog(window)
    dialog.setWindowTitle(tr("Find similar voice"))
    dialog.setAttribute(C.Qt.WidgetAttribute.WA_DeleteOnClose)
    layout = W.QVBoxLayout(dialog)
    if matches:
        message = tr(
            "Compare candidates by ear. A higher score means a closer voice match."
        )
    elif alternatives:
        message = tr(
            "No close matches. You can listen to lower-scoring excerpts or select a clearer reference."
        )
    else:
        message = tr("No other speech long enough to compare was found on this track.")
    note = W.QLabel(message)
    note.setWordWrap(True)
    layout.addWidget(note)
    table = W.QTableWidget(len(rows), 4)
    table.setHorizontalHeaderLabels(
        [tr("Start"), tr("End"), tr("Channel"), tr("Similarity")]
    )
    table.setSelectionBehavior(W.QAbstractItemView.SelectionBehavior.SelectRows)
    table.setSelectionMode(W.QAbstractItemView.SelectionMode.SingleSelection)
    table.setEditTriggers(W.QAbstractItemView.EditTrigger.NoEditTriggers)
    table.horizontalHeader().setSectionResizeMode(W.QHeaderView.ResizeMode.Stretch)
    table.verticalHeader().hide()
    more = W.QCheckBox(tr("Show lower-scoring excerpts"))
    more.setVisible(bool(alternatives))
    layout.addWidget(more)
    for i, row in enumerate(rows):
        times = [row[key] / rate for key in ("start", "end")]
        values = (
            *(f"{int(t // 60):02}:{t % 60:06.3f}" for t in times),
            str(first_channel + row["channel"]),
            f"{row['score']:.3f}",
        )
        for column, value in enumerate(values):
            table.setItem(i, column, W.QTableWidgetItem(value))
    layout.addWidget(table)
    auditioned = False

    def listen(a, b, channel):
        nonlocal auditioned
        try:
            window.player.play(data[:, channel : channel + 1], rate, a, b)
            auditioned = True
        except Exception as exc:
            window.error(tr("Could not open the playback device: {v0}", v0=exc))

    def listen_match():
        if table.currentRow() >= 0:
            match = rows[table.currentRow()]
            listen(match["start"], match["end"], match["channel"])

    def use_match():
        if table.currentRow() >= 0:
            match = rows[table.currentRow()]
            dialog.accept()
            if window.source.shape[1] > 1:
                window.channel.setCurrentIndex(
                    window.channel.findData(first_channel + match["channel"])
                )
            window.select_range(match["start"] / rate, match["end"] / rate)
            window.timeline.cursor = match["start"] / rate
            if (
                not window.timeline.left
                <= window.timeline.cursor
                < window.timeline.left + window.timeline.span
            ):
                window.timeline.left = min(
                    window.timeline.cursor,
                    max(0, window.timeline.duration - window.timeline.span),
                )
            window.timeline.update()

    transport = W.QHBoxLayout()
    sample = W.QPushButton(tr("Play reference"))
    sample.clicked.connect(lambda: listen(start, end, response["reference_channel"]))
    play = W.QPushButton(tr("Play match"))
    play.clicked.connect(listen_match)
    stop = W.QPushButton(tr("Stop"))
    stop.clicked.connect(window.player.pause)
    for button in (sample, play, stop):
        transport.addWidget(button)
    layout.addLayout(transport)
    buttons = W.QDialogButtonBox(W.QDialogButtonBox.StandardButton.Close)
    use = buttons.addButton(
        tr("Select on timeline"), W.QDialogButtonBox.ButtonRole.ActionRole
    )
    use.clicked.connect(use_match)
    buttons.rejected.connect(dialog.reject)
    layout.addWidget(buttons)
    table.cellDoubleClicked.connect(lambda *_: listen_match())

    def show_alternatives(visible):
        for i in range(len(matches), len(rows)):
            table.setRowHidden(i, not visible)
        count = len(rows) if visible else len(matches)
        if count and not 0 <= table.currentRow() < count:
            table.selectRow(0)
        if not count:
            table.setCurrentCell(-1, -1)
        play.setEnabled(bool(count))
        use.setEnabled(bool(count))

    more.toggled.connect(show_alternatives)
    show_alternatives(False)
    dialog.finished.connect(lambda _: window.player.pause() if auditioned else None)
    dialog.resize(
        C.QSize(560, 370).boundedTo(
            window.screen().availableGeometry().size() - C.QSize(32, 48)
        )
    )
    dialog.open()
