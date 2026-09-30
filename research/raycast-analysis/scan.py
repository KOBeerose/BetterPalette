import json, os, re, glob, collections, sys
S='/private/tmp/claude-502/-Users-tahaelghabi-Coding/8df67ae1-9217-4051-af7f-c40e70696311/scratchpad'
R=S+'/clones/rc-ext/extensions'
listings=[]
for f in sorted(glob.glob(S+'/sl_p*.json')): listings+=json.load(open(f))['data']
L={}
for x in listings:
    rp=(x.get('relative_path') or '').strip('/').split('/')[-1]
    L[rp]=x
allfiles=collections.defaultdict(list)
for line in open(S+'/rc-files.txt'):
    p=line.strip().split('/')
    if len(p)>2: allfiles[p[1]].append('/'.join(p[2:]))
imp_re=re.compile(r'import\s+(type\s+)?(?:(\w+)\s*,?\s*)?(?:\{([^}]*)\})?\s*(?:\*\s+as\s+(\w+))?\s*from\s*["\'](@raycast/(?:api|utils))["\']',re.S)
res=[]
for d in sorted(os.listdir(R)):
    pj=os.path.join(R,d,'package.json')
    try: m=json.load(open(pj))
    except Exception as e: print('bad',d,e,file=sys.stderr); continue
    e={'dir':d,'name':m.get('name'),'platforms':m.get('platforms'),'modes':[c.get('mode') for c in m.get('commands',[])],
       'ncmd':len(m.get('commands',[])),'tools':len(m.get('tools',[]) or []),'deps':list((m.get('dependencies') or {}).keys()),
       'apiver':(m.get('dependencies') or {}).get('@raycast/api'),
       'prefs':[p.get('type') for p in m.get('preferences',[])]+[p.get('type') for c in m.get('commands',[]) for p in c.get('preferences',[]) or []],
       'args':sum(len(c.get('arguments',[]) or []) for c in m.get('commands',[])),
       'interval':any(c.get('interval') for c in m.get('commands',[])),
       'api':collections.Counter(),'utils':collections.Counter(),'members':collections.Counter(),'flags':set()}
    src=''
    for f in glob.glob(os.path.join(R,d,'src','**','*.*'),recursive=True):
        if f.endswith(('.ts','.tsx','.js','.jsx')):
            try: src+=open(f,errors='ignore').read()+'\n'
            except: pass
    for mm in imp_re.finditer(src):
        pkg=mm.group(5); names=mm.group(3) or ''
        for n in names.split(','):
            n=n.strip().replace('type ','')
            if not n: continue
            n=n.split(' as ')[0].strip()
            (e['api'] if pkg=='@raycast/api' else e['utils'])[n]+=1
        if mm.group(4): e['flags'].add('ns_import')
    # member usage e.g. List.Item, Action.Push
    for base in ['List','Grid','Detail','Form','Action','ActionPanel','MenuBarExtra','AI','Clipboard','LocalStorage','Toast','OAuth','BrowserExtension','environment','Icon','Color','Keyboard','Cache','LaunchType','WindowManagement','Image']:
        if base in e['api']:
            for mem in set(re.findall(r'\b'+base+r'\.([A-Z]?\w+(?:\.\w+)?)',src)):
                e['members'][base+'.'+mem]+=1
    fl=e['flags']
    if re.search(r'runAppleScript|osascript|\bAppleScript\b|tell application',src): fl.add('applescript')
    if re.search(r'from\s+["\']swift:',src): fl.add('swift_import')
    if re.search(r'from\s+["\']rust:',src): fl.add('rust_import')
    if re.search(r'child_process|execa|\bspawn\(|execSync|execFile',src): fl.add('child_process')
    if re.search(r'runPowerShellScript|powershell',src,re.I): fl.add('powershell')
    if re.search(r'OAuth\.PKCEClient|OAuthService|withAccessToken|getAccessToken|useOAuth',src) or 'OAuth' in e['api']: fl.add('oauth')
    if re.search(r'\bAI\.ask\b',src) or 'useAI' in e['utils'] or 'AI' in e['api']: fl.add('ai')
    if e['tools']: fl.add('ai_tools')
    if 'BrowserExtension' in e['api']: fl.add('browser_ext')
    if 'menu-bar' in e['modes']: fl.add('menubar')
    if 'getSelectedText' in e['api'] or 'getSelectedFinderItems' in e['api']: fl.add('selection')
    if re.search(r'/Applications/|~/Library|Library/Application Support|\.app\b',src): fl.add('mac_paths')
    if re.search(r'process\.platform|isMac|isWindows|win32',src): fl.add('platform_branch')
    if re.search(r'\bsqlite|better-sqlite3|sql\.js|useSQL|executeSQL',src,re.I) or 'useSQL' in e['utils'] or 'executeSQL' in e['utils']: fl.add('sqlite')
    files=allfiles.get(d,[])
    bins=[f for f in files if re.search(r'(^|/)(bin|binary|binaries)/|\.(dylib|so|node|exe|dll)$',f) or (f.startswith('assets/') and '.' not in os.path.basename(f))]
    if bins: fl.add('binary_assets')
    if any(f.endswith('.swift') for f in files): fl.add('swift_files')
    if any(f.endswith('.applescript') or f.endswith('.scpt') for f in files): fl.add('applescript_files')
    li=L.get(d)
    e['downloads']=li['download_count'] if li else 0
    e['listed']=bool(li)
    e['flags']=sorted(fl)
    e['api']=dict(e['api']); e['utils']=dict(e['utils']); e['members']=dict(e['members'])
    res.append(e)
json.dump(res,open(S+'/an/scan.json','w'))
print(len(res), sum(r['listed'] for r in res))
