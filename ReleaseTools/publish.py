"""Private release, pinned owner, no stored secrets. Run from a clean, tagged commit."""
import os,sys,json,subprocess as sp,re,hashlib,http.client,ssl,urllib.parse
from pathlib import Path
from pack import version,dest,tracked,check
owner="HoriSama"
repo="ChuHe-LoongArch"
slug=owner+"/"+repo
url="https://github.com/"+slug+".git"
def require(ok,msg):
    if not ok:raise SystemExit(msg)
def git(*args):return sp.check_output(["git",*args],text=True).strip()
def api(method,path,data=None,asset=None,missing=False):
    host='uploads.github.com' if asset else 'api.github.com'
    headers={"User-Agent":"ChuHe-Release","Accept":"application/vnd.github+json","Authorization":"Bearer "+auth}
    body=None
    if data is not None:
        body=json.dumps(data).encode();headers["Content-Type"]="application/json"
    if asset:
        headers["Content-Type"]="application/octet-stream"
        headers["Content-Length"]=str(asset.stat().st_size)
        body=asset.open("rb")
    c=http.client.HTTPSConnection(host,timeout=900,context=ssl.create_default_context())
    try:
        c.request(method,path,body,headers);r=c.getresponse();raw=r.read()
        if r.status==404 and missing:return None
        require(200<=r.status<300,f"GitHub {method} {path}: HTTP {r.status} "+raw[:180].decode(errors='replace'))
        return json.loads(raw) if raw else {}
    finally:
        if asset:body.close()
        c.close()
def private():
    r=api('GET',base)
    require(r["full_name"]==slug and r["private"] and r["visibility"]=="private" and r["permissions"]["push"],"Private repository check failed")
    return r
def credentials():
    result=sp.run(["git","-c","credential.interactive=never","credential","fill"],
        input="protocol=https\nhost=github.com\nusername="+owner+"\n\n",text=True,
        env=dict(os.environ,GIT_TERMINAL_PROMPT="0",GCM_INTERACTIVE="Never"),capture_output=True)
    return dict(s.split('=',1) for s in result.stdout.splitlines() if '=' in s).get("password")
def main():
    global auth,base
    base="/repos/"+slug
    auth=credentials()
    require(auth,"Sign in with Git Credential Manager for "+owner)
    require(api("GET","/user")["login"]==owner,"Unexpected GitHub account")
    print("Account verified:",owner,flush=True)
    if '--identity' in sys.argv:return
    require(not git("status","--porcelain") and git("branch","--show-current")=="main","Commit reviewed changes on main first")
    sha=git("rev-parse","HEAD")
    require(git("rev-list","-n","1",version)==sha,"Tag does not match HEAD")
    for p in tracked():check(p)
    sums=dest/"SHA256SUMS.txt"
    assets={}
    for line in sums.read_text().splitlines():
        digest,name=line.split("  ")
        require(name in [f"ChuHe-{version}-{k}.zip" for k in ("Source","Runtime","Development")],"Unexpected asset")
        assets[name]=digest
    require(len(assets)==3,"Missing archive")
    assets[sums.name]=hashlib.sha256(sums.read_bytes()).hexdigest()
    for name,digest in assets.items():
        with (dest/name).open('rb') as f:require(hashlib.file_digest(f,'sha256').hexdigest()==digest,name)
    if not api("GET",base,missing=True):
        api("POST","/user/repos",dict(name=repo,private=True,auto_init=False,
            description="楚河寻宝智能车｜Unity 赛场与 QEMU LoongArch Linux C++ 主控联合仿真、回放和自动化测试"))
    r=private()
    if "origin" not in git("remote").splitlines():git("remote","add","origin",url)
    require(git("remote","get-url","--push","origin")==url,"Unexpected push target")
    refs=git("ls-remote","origin")
    if refs:
        require("refs/heads/main" in refs,"Unrelated repository")
        git("fetch","origin","main")
        git("merge-base","--is-ancestor","origin/main","HEAD")
    private()
    git("push","--atomic","-u","origin","main","refs/tags/"+version)
    require(api("GET",base+"/commits/"+version)["sha"]==sha,"Remote tag mismatch")
    release=next((v for v in api("GET",base+"/releases?per_page=100") if v["tag_name"]==version),None)
    if not release:
        release=api("POST",base+"/releases",dict(tag_name=version,name="楚河寻宝 "+version,
            body=Path("RELEASE.md").read_text(encoding="utf8"),draft=True,target_commitish=sha))
    endpoint=base+"/releases/"+str(release["id"])
    existing={v['name']:v for v in release['assets']}
    for name,digest in assets.items():
        private()
        if name not in existing:
            require(release["draft"],"Published release is immutable")
            print("Uploading",name,flush=True)
            existing[name]=api("POST",endpoint+"/assets?name="+urllib.parse.quote(name),asset=dest/name)
        obj=existing[name]
        require(obj["state"]=="uploaded" and obj["size"]==(dest/name).stat().st_size and obj.get("digest")=="sha256:"+digest,"Remote digest mismatch: "+name)
    private()
    if release["draft"]:api("PATCH",endpoint,dict(draft=False))
    final=api("GET",base+"/releases/tags/"+version)
    require(not final["draft"] and len(final["assets"])==4,"Release not complete")
    print(private()["html_url"],final["html_url"])
if __name__=="__main__":main()
