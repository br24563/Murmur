import subprocess,json,os,sys,http.server,threading,base64
exe=os.path.abspath(sys.argv[1]); root=os.path.abspath("out/x")
b=lambda o:base64.urlsafe_b64encode(json.dumps(o).encode()).decode().rstrip("=")
jwt=b({"alg":"none"})+"."+b({"email":"n@example.invalid","exp":4102444800,"https://api.openai.com/auth":{"chatgpt_plan_type":"plus","chatgpt_user_id":"u","chatgpt_account_id":"a"}})+".c2ln"
class H(http.server.BaseHTTPRequestHandler):
    def log_message(s,*a): pass
    def do_GET(s): s.send_response(404); s.send_header("content-length","2"); s.end_headers(); s.wfile.write(b"{}")
    do_POST=do_GET
srv=http.server.ThreadingHTTPServer(("127.0.0.1",0),H); threading.Thread(target=srv.serve_forever,daemon=True).start()
def go(n,orig,lower,dot,flag):
    h=f"{root}\\{n}\\home"; w=f"{root}\\{n}\\Folder"; os.makedirs(h); os.makedirs(w+("\\.codex" if dot else "")); q=json.dumps
    json.dump({"auth_mode":"chatgpt","OPENAI_API_KEY":None,"tokens":{"id_token":jwt,"access_token":jwt,"refresh_token":"x","account_id":"a"},"last_refresh":"2099-01-01T00:00:00Z"},open(h+"/auth.json","w"))
    c=f'openai_base_url="http://127.0.0.1:{srv.server_port}/v1"\nchatgpt_base_url="http://127.0.0.1:{srv.server_port}/b/"\n'
    for on,k in((orig,w),(lower,w.lower())): c+=f'[projects.{q(k)}]\ntrust_level="trusted"\n' if on else ""
    open(h+"/config.toml","w").write(c)
    if dot: open(w+"/.codex/config.toml","w").write('developer_instructions="P"\n[mcp_servers.fromproject]\ncommand="nothing"\n')
    env=dict(os.environ,CODEX_HOME=h)
    ks={"":[], "orig":[w],"lower":[w.lower()],"both":[w,w.lower()]}[flag]
    f=["-c","projects={"+",".join(q(k)+'={trust_level="untrusted"}' for k in ks)+"}"] if ks else []
    l=subprocess.run([exe,*f,"mcp","list","--json"],env=env,cwd=w,capture_output=True,text=True)
    try: names=[x["name"] for x in json.loads(l.stdout)]
    except Exception: names=l.stderr[-300:]
    p=subprocess.Popen([exe,"app-server",*f],env=env,cwd=w,stdin=-1,stdout=-1,stderr=subprocess.PIPE,text=True)
    def ask(i,m,pr):
        p.stdin.write(json.dumps({"id":i,"method":m,"params":pr})+"\n"); p.stdin.flush()
        for x in p.stdout:
            j=json.loads(x)
            if j.get("id")==i: return j
    ask(1,"initialize",{"clientInfo":{"name":"m","title":"m","version":"1"},"capabilities":{"experimentalApi":True}}); p.stdin.write('{"method":"initialized","params":{}}\n')
    r=ask(2,"thread/start",{"ephemeral":True,"cwd":w,"sandbox":"read-only","approvalPolicy":"never","environments":[]})
    p.kill(); e=p.stderr.read()
    print(n,"orig" if orig else "-","lower" if lower else "-","dot" if dot else "-","flag="+flag,"| servers",names,"|",json.dumps(r.get("error") or "started"),"|",[x[-220:] for x in e.splitlines() if "requirement" in x or "project" in x.lower()][:3],flush=True)
    print("   config after:",[x for x in open(h+"/config.toml").read().splitlines() if "projects" in x])
i=0
for a in [(1,1,1,"orig"),(1,0,1,"orig"),(0,1,1,"orig"),(0,0,1,"orig"),(1,1,0,"orig"),(1,1,1,""),(1,1,1,"lower"),(1,1,1,"both"),(0,1,1,"lower"),(0,1,1,"both"),(1,0,1,"both"),(0,0,0,"both"),(0,0,1,"")]:
    i+=1
    try: go(f"v{i}",*a)
    except Exception as e: print(i,a,repr(e))
