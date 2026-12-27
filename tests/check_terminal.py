"""Exercise a public consumer via real pipes and a sized pseudoterminal."""
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import time

EXE = Path(sys.argv[1]).resolve()
ENV = {key: value for key, value in os.environ.items()
       if key not in {"CI", "GITHUB_ACTIONS", "NO_COLOR", "FORCE_COLOR", "R3CLI_CONFIG"}}
ENV.update(TERM="xterm-256color", COLORTERM="truecolor")


def redirected(options):
    p = subprocess.run([EXE, "activity"], env=ENV | options, stdin=subprocess.DEVNULL,
                       capture_output=True, timeout=15, check=True)
    assert json.loads(p.stdout) == {"ok": True}
    assert b"\x1b" not in p.stderr and "Ready café 雪" in p.stderr.decode(), p.stderr
    assert len(p.stderr.splitlines()) == 3, p.stderr


def terminal(case, width=40, height=24, *, stdout=False, options=None, raw_output=False):
    import fcntl
    import pty
    import select
    import struct
    import termios
    import pyte

    master, slave = pty.openpty()
    data = bytearray()

    def resize(columns):
        fcntl.ioctl(slave, termios.TIOCSWINSZ, struct.pack("HHHH", height, columns, 0, 0))

    def receive(until):
        deadline = time.monotonic() + 15
        while not until():
            if time.monotonic() > deadline:
                raise TimeoutError((case, bytes(data)))
            if select.select([master], [], [], 0.05)[0]:
                data.extend(os.read(master, 65536))
            elif child.poll() is not None:
                break

    try:
        resize(width)
        if raw_output:
            attributes = termios.tcgetattr(slave)
            attributes[1] &= ~termios.OPOST
            termios.tcsetattr(slave, termios.TCSANOW, attributes)
        command = [EXE, case] + (["stdout"] if stdout else [])
        with subprocess.Popen(command, env=ENV | (options or {}), stdin=subprocess.PIPE,
                              stdout=slave if stdout or case == "shared" else subprocess.PIPE,
                              stderr=subprocess.PIPE if stdout else slave) as child:
            try:
                if case in {"resize", "motion", "bindings"} or case.startswith("clipped"):
                    marker = {"resize": b"Original", "motion": b"Y Working",
                              "bindings": b"after", "clipped-timed": b"Y Working"}.get(case, b"Line 3")
                    receive(lambda: marker in data)
                    assert marker in data, data
                    if case in {"resize", "clipped-resize"}:
                        resize(width + 10)
                    if case.startswith("clipped"):
                        assert b"Line 12" not in data, data
                    child.stdin.write(b"\n")
                    child.stdin.flush()
                receive(lambda: False)
                out, err = child.communicate(timeout=5)
                assert child.returncode == 0 and not err, (data, err)
                if out is not None:
                    assert json.loads(out) == {"ok": True}
            finally:
                if child.poll() is None:
                    child.kill()
    finally:
        os.close(slave)
        os.close(master)
    raw = data.decode()
    screen = pyte.Screen(width, height)
    stream = pyte.Stream(screen)
    sentinel = "Outside"[:width]
    stream.feed(sentinel + "\r\n" + raw)
    lines = [line.strip() for line in screen.display if line.strip()]
    if height == 1:
        return raw, lines
    if not case.startswith("clipped"):
        assert lines[0] == sentinel, (case, raw, lines)
    print(case, width, len(data), lines)
    return raw, lines[1:]


def unix(config):
    for width in (40, 100):
        raw, lines = terminal("activity", width)
        assert "\x1b[" in raw and "Starting" not in str(lines) and len(lines) == 2, raw
        assert "Complete" in lines[0] and "Ready café 雪" in lines[1], lines
        assert terminal("width", width, stdout=True)[1] == ["=" * width]
    plain = {"NO_COLOR": "1"}
    # A host in raw output mode will not translate LF to CRLF for us.
    assert terminal("views", options=plain, raw_output=True)[1] == ["Tall A", "Tall B", "Tall C", "Tall D"]
    # There must always be room for a trailing cursor row before taking ownership.
    raw, _ = terminal("activity", height=1, options=plain)
    assert "\x1b" not in raw and "Starting" in raw and "Complete" in raw, raw
    raw, _ = terminal("tree", 5, options=plain)
    assert "└ 1️⃣" in raw, raw
    raw, lines = terminal("middle", options=plain)
    assert raw.count("Fixed A") == 2, raw
    assert lines == ["Header", "Final", "Done", "Last"], lines
    raw, lines = terminal("traffic", options=plain)
    assert raw.count("Fixed 1\r") == 1, "Static rows were unnecessarily redrawn"
    assert lines == [f"Fixed {i}" for i in range(1, 11)] + ["Status 100"], lines
    assert terminal("views", options=plain)[1] == ["Tall A", "Tall B", "Tall C", "Tall D"]
    assert terminal("remove", options=plain)[1] == ["Replacement"]
    assert terminal("bindings", options=plain)[1] == ["after"]
    assert terminal("resize", options=plain)[1] == ["Original", "Resized", "Stable"]
    assert terminal("borrowed", options=plain)[1] == ["Original", "Borrowed", "Stable"]
    assert terminal("shared", options=plain)[1][:3] == ["Original", "Other channel", "Stable"]
    raw, lines = terminal("motion", options=plain)
    assert "X Working" in raw and len(lines) == 1 and "Working" in lines[0], raw
    raw, lines = terminal("stages", options=plain)
    assert "100%" in str(lines) and "25%" not in str(lines), raw
    assert terminal("empty", options=plain)[1] == ["Visible"]
    for case in ("clipped", "clipped-resize", "clipped-borrowed", "clipped-timed"):
        raw, _ = terminal(case, height=5, options=plain)
        assert raw.count("Line 12") == 1, raw
        if case in {"clipped-borrowed", "clipped-resize"}:
            last = raw[raw.rindex("Line 1\r"):]
            assert list(filter(None, last.splitlines())) == [f"Line {i}" for i in range(1, 13)], raw
            if case == "clipped-borrowed":
                assert "\x1b" not in raw.split("Intervening output")[1], raw
        if case == "clipped-timed":
            assert raw.count("X Working") == 1, raw
    for options in ({"CI": "true"}, {"TERM": "dumb"}, {"TERM": "unknown"}, {"R3CLI_CONFIG": config}):
        raw, lines = terminal("activity", options=options | plain)
        assert "\x1b" not in raw and len(lines) == 3, raw
    forced = Path(config).with_name("explicit motion.toml")
    forced.write_text('[output]\nmotion="always"\n')
    raw, lines = terminal("motion", options=plain | {"CI": "true", "R3CLI_CONFIG": str(forced)})
    assert "Y Working" in raw and len(lines) == 1, raw


def windows(folder):
    from presentation_acceptance.terminal_driver import CONPTY_SCREEN_HELPERS, _capture_conpty

    # Read the actual character buffer after the consumer exits, before closing ConPTY.
    driver = CONPTY_SCREEN_HELPERS + r"""
import time
with subprocess.Popen(sys.argv[3:], stdin=subprocess.PIPE, stdout=subprocess.PIPE) as child:
    try:
        marker = {"motion": "Y Working", "bindings": "after"}.get(sys.argv[4])
        if marker:
            deadline = time.monotonic() + 10
            while not any(marker in line for line in visible_rows(kernel, screen)):
                if child.poll() is not None or time.monotonic() >= deadline:
                    raise AssertionError((marker, visible_rows(kernel, screen)))
                time.sleep(.01)
        output, _ = child.communicate(input=b"\n" if marker else None, timeout=10)
        assert child.returncode == 0 and json.loads(output) == {"ok": True}, output
    finally:
        if child.poll() is None:
            child.kill()
rows = [line.strip() for line in visible_rows(kernel, screen) if line.strip()]
Path(sys.argv[1], "snapshot.json").write_text(json.dumps(rows), encoding="utf-8")
"""
    for case in ("activity", "views", "stages", "remove", "bindings", "motion", "middle", "empty"):
        _capture_conpty(folder, "probe", [str(EXE), case], ENV, 42, driver_source=driver)
        lines = json.loads((folder / "snapshot.json").read_text(encoding="utf-8"))
        print(case, lines)
        if case == "activity":
            assert len(lines) == 2 and "Complete" in lines[0] and "Ready" in lines[1], lines
        if case == "views":
            assert lines == ["Tall A", "Tall B", "Tall C", "Tall D"], lines
        if case == "stages":
            assert "100%" in str(lines) and "25%" not in str(lines), lines
        if case == "remove":
            assert lines == ["Replacement"], lines
        if case == "bindings":
            assert lines == ["after"], lines
        if case == "motion":
            assert len(lines) == 1 and "Working" in lines[0], lines
        if case == "middle":
            assert lines == ["Header", "Final", "Done", "Last"], lines
        if case == "empty":
            assert lines == ["Visible"], lines


with tempfile.TemporaryDirectory() as folder:
    config = Path(folder, "audit settings.toml")
    config.write_text('[output]\ncolour="never"\ncharacters="ascii"\nmotion="never"\n')
    redirected({})
    redirected({"R3CLI_CONFIG": str(config)})
    if os.name == "posix":
        unix(str(config))
    elif os.name == "nt":
        windows(Path(folder))
