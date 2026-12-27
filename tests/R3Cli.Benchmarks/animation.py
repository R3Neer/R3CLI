"""Measure frame delivery, CPU time and VT traffic in a Linux PTY."""
import errno
import fcntl
import os
from pathlib import Path
import pty
import select
import struct
import subprocess
import sys
import termios
import time


def cpu_time(pid):
    fields = Path(f"/proc/{pid}/stat").read_text().rsplit(")", 1)[1].split()
    return (int(fields[11]) + int(fields[12])) / os.sysconf("SC_CLK_TCK")


def measure(exe, count):
    env = os.environ | {"TERM": "xterm-256color", "NO_COLOR": "1"}
    for key in ("CI", "R3CLI_CONFIG"):
        env.pop(key, None)
    master, slave = pty.openpty()
    fcntl.ioctl(slave, termios.TIOCSWINSZ, struct.pack("HHHH", 24, 80, 0, 0))

    def read():
        if not select.select([master], [], [], .01)[0]:
            return b""
        try:
            return os.read(master, 65536)
        except OSError as error:
            if error.errno == errno.EIO:
                return b""
            raise

    try:
        with subprocess.Popen([exe, "animate", str(count)], env=env, stdin=subprocess.PIPE,
                              stdout=subprocess.DEVNULL, stderr=slave) as child:
            try:
                initial = bytearray()
                deadline = time.monotonic() + 15
                while b"Stable text row" not in initial:
                    assert time.monotonic() < deadline and child.poll() is None
                    initial.extend(read())
                start = time.monotonic()
                before = cpu_time(child.pid)
                traffic = bytearray()
                while time.monotonic() < start + .75:
                    traffic.extend(read())
                spent = cpu_time(child.pid) - before
                elapsed = time.monotonic() - start
                child.stdin.write(b"\n")
                child.stdin.flush()
                deadline = time.monotonic() + 15
                while child.poll() is None:
                    assert time.monotonic() < deadline
                    read()
                assert child.returncode == 0
                return round(spent, 3), round(elapsed, 3), traffic.count(b"Working"), len(traffic)
            finally:
                if child.poll() is None:
                    child.kill()
    finally:
        os.close(slave)
        os.close(master)


if __name__ == "__main__":
    print("sample,rows,cpu_seconds,elapsed_seconds,frames,bytes")
    for sample in range(1, 6):
        for rows in (24, 5000):
            print(sample, rows, *measure(Path(sys.argv[1]).resolve(), rows), sep=",", flush=True)
