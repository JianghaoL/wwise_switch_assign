"""
离线开发用的假 WAAPI HTTP 服务器（不是交付物的一部分）。
模拟一个 Footsteps_Switch 容器：Grass 已分配、Wood 缺 Switch、两个 Mud 重名、stone 大小写不一致、
Snow 是空分配、Surface Group 还被 Bodyfall_Switch 共用、没有 Default Switch。

运行：python tools/fake_waapi_server.py   （监听 127.0.0.1:8099）
然后：dotnet run --project src/SwitchAssign.Cli -- --port 8099

返回格式已按 2024.1.3 实测（probe_out）对齐：引用属性只带 id/name，未设置时为 {"id": 全零 GUID}；
出错时 HTTP 500 + {"uri","message","details"}。
调用日志打印在 stderr。
"""
import json, re, sys
from http.server import BaseHTTPRequestHandler, HTTPServer
OBJ = {
 "{C}": {"id":"{C}","name":"Footsteps_Switch","type":"SwitchContainer",
         "@SwitchGroupOrStateGroup":{"id":"{G}","name":"Surface"},
         "@DefaultSwitchOrState":{"id":"{00000000-0000-0000-0000-000000000000}","name":""}},
 "{G}": {"id":"{G}","name":"Surface","type":"SwitchGroup"},
}
CHILDREN = {"{C}":[{"id":"{s1}","name":"Grass","type":"Sound"},{"id":"{s2}","name":"Wood","type":"Sound"},
                   {"id":"{s3}","name":"Mud","type":"Sound"},{"id":"{s4}","name":"Mud","type":"Sound"},
                   {"id":"{s5}","name":"stone","type":"Sound"}],
            "{G}":[{"id":"{w1}","name":"Grass","type":"Switch"},{"id":"{w2}","name":"Stone","type":"Switch"},{"id":"{w3}","name":"Snow","type":"Switch"}]}
REFS = {"{G}":[{"id":"{C}","name":"Footsteps_Switch","type":"SwitchContainer"},{"id":"{C2}","name":"Bodyfall_Switch","type":"SwitchContainer"}]}
ASSIGN = [{"child":"{s1}","stateOrSwitch":"{w1}"}]
CALLS = []
class H(BaseHTTPRequestHandler):
    def log_message(self,*a): pass
    def err(self, uri, msg):
        out=json.dumps({"details":{},"message":msg,"uri":uri}).encode()
        self.send_response(500); self.send_header("Content-Type","application/json"); self.end_headers(); self.wfile.write(out)
        sys.stderr.write(f"ERROR {uri} {msg}\n")
    def do_POST(self):
        b = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        uri, a = b["uri"], b["args"]; CALLS.append(uri)
        r = {}
        if uri=="ak.wwise.core.getInfo": r={"displayName":"Wwise (fake)","version":{"year":2024,"major":1,"minor":3,"build":8749}}
        elif uri=="ak.wwise.waapi.getFunctions": r={"functions":["ak.wwise.core.object.get","ak.wwise.core.object.create","ak.wwise.core.switchContainer.getAssignments","ak.wwise.core.switchContainer.addAssignment","ak.wwise.core.undo.beginGroup","ak.wwise.core.undo.endGroup","ak.wwise.core.undo.undo","ak.wwise.core.undo.cancelGroup","ak.wwise.core.object.setReference","ak.wwise.core.switchContainer.removeAssignment","ak.wwise.ui.getSelectedObjects"]}
        elif uri=="ak.wwise.ui.getSelectedObjects": r={"objects":[{"id":"{C}"}]}
        elif uri=="ak.wwise.core.object.get":
            w=a["waql"]; gid=re.search(r'"(\{[^}]*\})"',w).group(1)
            if gid not in OBJ and gid not in CHILDREN and not any(gid==c["id"] for cs in CHILDREN.values() for c in cs):
                return self.err("ak.wwise.query.invalid_query", w + " - Object not found")
            if "select children" in w: r={"return":CHILDREN.get(gid,[])}
            elif "referencesTo" in w: r={"return":REFS.get(gid,[])}
            else: r={"return":[OBJ[gid]] if gid in OBJ else [c for cs in CHILDREN.values() for c in cs if c["id"]==gid][:1]}
        elif uri=="ak.wwise.core.switchContainer.getAssignments": r={"return":ASSIGN}
        elif uri=="ak.wwise.core.object.create":
            nid="{new-"+a["name"]+"}"; CHILDREN["{G}"].append({"id":nid,"name":a["name"],"type":a["type"]}); r={"id":nid,"name":a["name"]}
        elif uri=="ak.wwise.core.switchContainer.addAssignment": ASSIGN.append(a)
        out=json.dumps(r).encode(); self.send_response(200); self.send_header("Content-Type","application/json"); self.end_headers(); self.wfile.write(out)
        sys.stderr.write(f"{uri} {json.dumps(a, ensure_ascii=False)}\n")
HTTPServer(("127.0.0.1",8099),H).serve_forever()
