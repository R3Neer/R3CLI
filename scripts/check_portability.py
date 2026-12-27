"""Run independent managed and Native AOT presentation consumers on the host platform."""
import os
from pathlib import Path
import subprocess
import sys
import tempfile


def run(*command):
    print("+", *command, flush=True)
    subprocess.run(command, check=True)


def check(project, executable):
    if project == "R3Cli.TerminalProbe":
        run(sys.executable, "tests/check_terminal.py", executable)
    else:
        run(executable)


def main(rid):
    extension = ".exe" if os.name == "nt" else ""
    run("dotnet", "run", "--project", "tests/R3Cli.RenderingContract", "-c", "Release")
    for project in ("R3Cli.SessionContract", "R3Cli.TerminalProbe"):
        source = Path("tests", project)
        name = project + extension
        run("dotnet", "build", source, "-c", "Release", "-warnaserror")
        check(project, source / "bin/Release/net11.0" / name)
        with tempfile.TemporaryDirectory() as native:
            run("dotnet", "publish", source, "-c", "Release", "-r", rid, "-o", native,
                "-p:PublishAot=true", "-p:TrimmerSingleWarn=false", "-p:ILLinkTreatWarningsAsErrors=true",
                "-p:IlcTreatWarningsAsErrors=true", "-warnaserror")
            check(project, Path(native, name))


if __name__ == "__main__":
    main(sys.argv[1])
