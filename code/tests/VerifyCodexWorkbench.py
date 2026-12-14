"""Exercise the isolated Windows WPF host through Codex app-server without a model turn."""
from pathlib import Path
import json
import os
import queue
import subprocess
import threading
import uuid

root = Path(__file__).resolve().parents[1] / ".verification"
pipe = "BigBlueFish.Test." + uuid.uuid4().hex
home = root / pipe
home.mkdir()
bridge = root / "mcp-bridge" / "BigBlueFish.Mcp.exe"
runner = root / "workbench" / "RunnerVerification.exe"
env = dict(os.environ, CODEX_HOME=str(home))
env["DOTNET_ROOT"] = str(Path(env["LOCALAPPDATA"]) / "BigBlueFish-dev" / "dotnet")
kwargs = dict(stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True, encoding="utf8",
              cwd=home, creationflags=subprocess.CREATE_NO_WINDOW, env=env)
fixture = subprocess.Popen([runner, "--workbench-pipe", pipe, home], **kwargs)
client = None
try:
    assert fixture.stdout.readline().strip() == "WORKBENCH-READY"
    client = subprocess.Popen(["codex","app-server","-c", "mcp_servers.fish.command="+json.dumps(str(bridge)),
        "-c", "mcp_servers.fish.args="+json.dumps(["--pipe", pipe])], stderr=subprocess.DEVNULL, **kwargs)
    inbox = queue.Queue()
    def pump():
        for line in client.stdout:
            inbox.put(json.loads(line))
        inbox.put(None)
    threading.Thread(target=pump,daemon=True).start()
    def rpc(i,method,params):
        req = dict(method=method,params=params)
        if i is not None:
            req["id"] = i
        print(json.dumps(req), file=client.stdin,flush=True)
        if i is None:
            return
        while True:
            msg = inbox.get(timeout=25)
            if msg is None:
                raise RuntimeError("Codex exited")
            if msg.get("id") == i:
                if "error" in msg:
                    raise RuntimeError(msg["error"])
                return msg["result"]
    rpc(1,"initialize",dict(clientInfo=dict(name="fish_test",version="1"),capabilities=dict(experimentalApi=True)))
    rpc(None,"initialized",{})
    thread = rpc(2,"thread/start",dict(ephemeral=True,cwd=str(home),approvalPolicy="never",sandbox="read-only"))["thread"]["id"]
    for i,(task,state) in enumerate([("a","running"),("b","running"),("a","waiting_user"),
                                    ("b","failed"),("a","completed"),("a","running")],3):
        response = rpc(i,"mcpServer/tool/call",dict(server="fish",threadId=thread,tool="report_task_status",
            arguments=dict(source="Codex",title="fixture",project="fish",task_id=task,status=state)))
        result = json.loads(response["content"][0]["text"])
        assert result["accepted"] == (i != 8) and result["status"] == ("completed" if i==8 else state),result
        print("PASS",task,state,result)
    assert json.loads((home/"agent-active.json").read_text()) == []
    assert len(json.loads((home/"notices.json").read_text())["Items"]) == 3
finally:
    for proc in [client,fixture]:
        if proc is not None:
            proc.stdin.close()
            try:
                proc.wait(timeout=5)
            except subprocess.TimeoutExpired:
                proc.kill()
                proc.wait()
