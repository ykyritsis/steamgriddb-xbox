"""Undo everything, against a made-up library: undo.py <LibraryManagerHelper.exe> <empty folder to work in>"""
import os,sys,json,hashlib,subprocess,shutil,stat,time
exe,w=sys.argv[1],sys.argv[2]
def rm(f,p,e): os.chmod(p,stat.S_IWRITE); f(p)
if os.path.exists(w): shutil.rmtree(w,onerror=rm)
def put(p,b,ro=False):
    p=os.path.join(w,p); os.makedirs(os.path.dirname(p),exist_ok=True); open(p,'wb').write(b)
    if ro: os.chmod(p,stat.S_IREAD)
    return p
def get(p):
    p=os.path.join(w,p); return open(p,'rb').read() if os.path.isfile(p) else None
T='xbox/ThirdPartyLibraries/Steam/'
put(T+'steam_1.png',b'mine',True); put(T+'steam_1.bak',b'orig'); put(T+'steam_1.new',b'mine'); put(T+'steam_1_v2.png',b'mine',True)
put(T+'steam_2.png',b'found',True); put(T+'steam_2.new',b'found')
put(T+'steam_3.png',b'untouched')
put('xbox/CustomLibraryManagement/Images/a.png',b'mine',True); put('xbox/CustomLibraryManagement/Images/a.bak',b'orig')
put('xbox/ThirdPartyLibraries/CustomLibraryManagement/CustomLibraryManagement.manifest',b'{}')
def ent(i,t): 
    body=bytes([8,i,16,i,26,len(t)])+t; return bytes([10,len(body)])+body
put('ubi/configurations',ent(5,b'version: 2.0\ntheirs')+ent(6,b'# made by Xbox Library Manager\nx'))
def steam(split,body): 
    put('steam/appcache/appinfo.vdf',body)
    if split: put('steam/appcache/appinfo/appinfo_00.vdf',b'x')
sha=lambda b: hashlib.sha256(b).hexdigest().upper()
g=os.path.join(w,'Game')
put('Game/game.exe',b'game'); put('Game/dxgi.dll',b'opti'); put('Game/.optihelper-backup/dxgi.dll',b'theirs'); put('Game/extra/o.dll',b'o')
put('state/Companion/optiscaler/installs/'+hashlib.sha1(os.path.normpath(g).lower().encode()).hexdigest().upper()[:16]+'.json',json.dumps({"folder":os.path.normpath(g),"proxy":"dxgi.dll","files":[{"path":"dxgi.dll","sha256":sha(b'opti'),"backup":".optihelper-backup\\dxgi.dll"},{"path":"extra\\o.dll","sha256":sha(b'o')}]}).encode())
put('state/Companion/optiscaler/installs/gone.json',json.dumps({"folder":"Q:\\Nope","proxy":"dxgi.dll","files":[]}).encode())
def run():
    a=[exe,'undo']+sum([[k,os.path.normpath(os.path.join(w,v))] for k,v in {'--state':'state','--xbox':'xbox','--steam':'steam','--ubisoft':'ubi'}.items()],[])
    return subprocess.run(a,capture_output=True,text=True,timeout=60,creationflags=0x08000000).stdout.strip()
bad=0
def ck(n,ok):
    global bad; print('ok  ' if ok else 'FAIL',n); bad+=not ok
steam(True,b'ours'); print(run())
ck('original cover back',get(T+'steam_1.png')==b'orig'); ck('twin name too',get(T+'steam_1_v2.png')==b'orig')
ck('cover without original stays, writable',get(T+'steam_2.png')==b'found' and os.access(os.path.join(w,T+'steam_2.png'),os.W_OK))
ck('untouched cover',get(T+'steam_3.png')==b'untouched'); ck('added game cover',get('xbox/CustomLibraryManagement/Images/a.png')==b'orig')
ck('no .bak/.new left',not [f for _,_,fs in os.walk(os.path.join(w,'xbox')) for f in fs if f.endswith(('.bak','.new'))])
ck('list of added games kept',get('xbox/ThirdPartyLibraries/CustomLibraryManagement/CustomLibraryManagement.manifest')==b'{}')
ck('steam file gone, parts kept',get('steam/appcache/appinfo.vdf') is None and get('steam/appcache/appinfo/appinfo_00.vdf')==b'x')
ck('ubisoft: theirs kept',get('ubi/configurations')==ent(5,b'version: 2.0\ntheirs'))
ck('optiscaler out, own dll back',get('Game/dxgi.dll')==b'theirs' and not os.path.exists(os.path.join(w,'Game/extra')) and get('Game/game.exe')==b'game')
ck('switched off',get('state/Steam/off') is not None)
r=run(); print(r); ck('second time: nothing to do','covers=0;steam=0;ubisoft=0' in r and get('state/Companion/optiscaler/installs/gone.json') is not None)
shutil.rmtree(os.path.join(w,'steam')); steam(False,b'plain Steam'); run(); ck("Steam's own file stays",get('steam/appcache/appinfo.vdf')==b'plain Steam')
put('steam/appcache/appinfo.vdf',b'aa xbox-library-manager bb'); r=run(); open_=b'steam.exe' in subprocess.run(['tasklist'],capture_output=True,creationflags=0x08000000).stdout.lower()
ck('added-to file: %s'%('kept while Steam is open' if open_ else 'removed'),(get('steam/appcache/appinfo.vdf') is not None)==open_ and ('Steam is open' in r)==open_)
put('steam/appcache/appinfo/appinfo_00.vdf',b'x'); p=put('steam/appcache/appinfo.vdf',b'newer'); os.utime(p,(time.time()+99,)*2); run(); ck("Steam's newer file stays",get('steam/appcache/appinfo.vdf')==b'newer')
print('problems:',bad)
sys.exit(1 if bad else 0)
