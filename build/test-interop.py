"""Run against the Debug CLI built by dotnet build DBI.ModbusSlave.sln -c Debug."""
import json
import queue
import subprocess
import sys
import tempfile
import threading
from pathlib import Path

try:
    from pymodbus.client import ModbusTcpClient
except ImportError:
    print("skipped: install with python -m pip install pymodbus==3.11.4, then python build/test-interop.py")
    sys.exit(0)

ROOT = Path(__file__).resolve().parents[1]
CLI = ROOT / "src/DBI.ModbusSlave.Cli/bin/Debug/net8.0/DBI.ModbusSlave.Cli.dll"


def check_client(port):
    with ModbusTcpClient("127.0.0.1", port=port, timeout=2, retries=0) as client:
        unit = {"device_id": 42}
        assert not client.write_coil(2, True, **unit).isError()
        assert client.read_coils(2, count=1, **unit).bits[0]
        assert not client.write_coils(2, [False, True, True], **unit).isError()
        assert client.read_coils(2, count=3, **unit).bits[:3] == [False, True, True]
        assert not client.write_register(20, 4321, **unit).isError()
        assert client.read_holding_registers(20, count=1, **unit).registers == [4321]
        assert not client.write_registers(20, [37, 42], **unit).isError()
        assert client.read_holding_registers(20, count=2, **unit).registers == [37, 42]
        assert client.read_holding_registers(500, count=1, **unit).exception_code == 2
        assert not client.read_holding_registers(77, count=1, **unit).isError()
        client.socket.settimeout(2)
        assert client.socket.recv(1) == b"", "disconnect rule must close after its reply"


def main():
    profile = json.loads((ROOT / "samples/demo-energy-meter.json").read_text(encoding="utf-8-sig"))
    profile["transport"].update(type="tcp", bindAddress="127.0.0.1", port=0,
                                unitIdPolicy="map", unitMap={"42": 1})
    profile["devices"][0]["faults"] = [dict(functionCode=3, addressStart=77, addressEnd=77,
                                           probability=1, action="disconnect")]
    with tempfile.TemporaryDirectory() as directory:
        path = Path(directory) / "interop.json"
        path.write_text(json.dumps(profile), encoding="utf-8")
        with subprocess.Popen(["dotnet", str(CLI), "run", str(path)], stdout=subprocess.PIPE,
                              stderr=subprocess.STDOUT, text=True) as server:
            try:
                lines = queue.Queue()
                threading.Thread(target=lambda: lines.put(server.stdout.readline()), daemon=True).start()
                startup = lines.get(timeout=10).strip()
                if not startup.startswith("Running tcp "):
                    raise RuntimeError(f"CLI startup failed: {startup}")
                check_client(int(startup.split()[-1]))
            finally:
                server.terminate()
                server.wait(timeout=5)
    print("PASS FC1/3/5/6/15/16, exception 02, map 42->1, disconnect after response")


if __name__ == "__main__":
    main()
