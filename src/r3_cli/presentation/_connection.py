"""Authenticated local transport for the Python presentation session."""

from __future__ import annotations

import secrets
import socket
import subprocess
from time import monotonic

from ._transport import AdapterError, Bridge, dumps, loads


MAX_FRAME_SIZE = 8 * 1024 * 1024


class LocalConnection:
    def __init__(self, process, connection, reader):
        self._process = process
        self._socket = connection
        self._reader = reader

    @classmethod
    def open(cls, bridge: Bridge) -> LocalConnection:
        token = secrets.token_hex(32)
        deadline = monotonic() + 10
        with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as listener:
            listener.bind(("127.0.0.1", 0))
            listener.listen()
            try:
                process = subprocess.Popen(bridge.command("--session-v2"), stdin=subprocess.PIPE)
            except OSError as error:
                raise AdapterError("Bridge.Transport", str(error)) from error
            try:
                with process.stdin as bootstrap:
                    bootstrap.write(dumps({
                        "version": 2, "port": listener.getsockname()[1], "token": token,
                    }).encode("utf-8") + b"\n")

                while process.poll() is None and (remaining := deadline - monotonic()) > 0:
                    listener.settimeout(min(0.25, remaining))
                    try:
                        connection, _ = listener.accept()
                    except TimeoutError:
                        continue
                    accepted = False
                    try:
                        hello = _receive_hello(connection, min(deadline, monotonic() + 0.5))
                        if (isinstance(hello, dict) and set(hello) == {"version", "op", "token"}
                                and type(hello["version"]) is int and hello["version"] == 2
                                and hello["op"] == "hello" and isinstance(hello["token"], str)
                                and hello["token"].isascii()
                                and secrets.compare_digest(hello["token"], token)):
                            connection.settimeout(None)
                            connection.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
                            accepted = True
                            return cls(process, connection, connection.makefile("rb"))
                    except (OSError, ValueError):
                        pass
                    finally:
                        if not accepted:
                            connection.close()
                raise AdapterError("Bridge.Transport", "The local bridge did not complete its handshake.")
            except BaseException as error:
                _stop_process(process)
                if isinstance(error, OSError):
                    raise AdapterError("Bridge.Transport", str(error)) from error
                raise

    def exchange(self, message: bytes) -> bytes:
        self._socket.sendall(message + b"\n")
        return _read_frame(self._reader)

    def close(self) -> None:
        try:
            self._reader.close()
        finally:
            self._socket.close()
            _stop_process(self._process)


def _receive_hello(connection: socket.socket, deadline: float):
    frame = bytearray()
    while len(frame) < 512:
        remaining = deadline - monotonic()
        if remaining <= 0:
            raise TimeoutError("The bridge hello timed out.")
        connection.settimeout(remaining)
        chunk = connection.recv(512 - len(frame))
        if not chunk:
            break
        frame.extend(chunk)
        if b"\n" in frame:
            if frame.count(b"\n") == 1 and frame.endswith(b"\n"):
                return loads(bytes(frame))
            break
    raise ValueError("The bridge sent an invalid hello.")


def _read_frame(reader) -> bytes:
    frame = reader.readline(MAX_FRAME_SIZE + 3)
    if not frame:
        raise OSError("The bridge closed the presentation connection.")
    if not frame.endswith(b"\n"):
        raise ValueError("The bridge sent an incomplete or oversized frame.")
    frame = frame.removesuffix(b"\n").removesuffix(b"\r")
    if len(frame) > MAX_FRAME_SIZE:
        raise ValueError("The bridge sent an oversized frame.")
    return frame


def _stop_process(process) -> None:
    try:
        process.wait(timeout=3)
    except subprocess.TimeoutExpired:
        process.kill()
        process.wait()
