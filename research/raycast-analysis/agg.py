import json,collections
S='/private/tmp/claude-502/-Users-tahaelghabi-Coding/8df67ae1-9217-4051-af7f-c40e70696311/scratchpad'
res=json.load(open(S+'/an/scan.json'))
N=len(res); print('N',N)
top=sorted(res,key=lambda r:-r['downloads'])
T100=top[:100]; T500=top[:500]
def pct(n,d=N): return f"{n} ({100*n/d:.1f}%)"
api=collections.Counter(); ut=collections.Counter(); mem=collections.Counter()
for r in res:
    for k in r['api']: api[k]+=1
    for k in r['utils']: ut[k]+=1
    for k in r['members']: mem[k]+=1
print('API exports used by #extensions:'); print(', '.join(f"{k}:{v}" for k,v in api.most_common(120)))
print('\nUTILS:'); print(', '.join(f"{k}:{v}" for k,v in ut.most_common(60)))
print('\nMEMBERS:'); print(', '.join(f"{k}:{v}" for k,v in mem.most_common(150)))
print('\nno @raycast/api import at all:', sum(1 for r in res if not r['api']))
print('uses utils:', pct(sum(1 for r in res if r['utils'])))
# platforms
pc=collections.Counter(tuple(r['platforms']) if r['platforms'] else None for r in res); print('\nplatforms',pc)
for grp,name in [(res,'all'),(T100,'top100'),(T500,'top500')]:
    n=len(grp)
    fl=collections.Counter(f for r in grp for f in r['flags'])
    print(f'\n[{name}] flags:', {k:f"{v} ({100*v/n:.0f}%)" for k,v in fl.most_common()})
    print(f'[{name}] windows declared:', sum(1 for r in grp if r['platforms'] and 'Windows' in r['platforms']), 'no platforms field:', sum(1 for r in grp if not r['platforms']), 'macOS-only explicit:', sum(1 for r in grp if r['platforms']==['macOS']))
    mc=collections.Counter(m for r in grp for m in set(r['modes']))
    print(f'[{name}] modes (ext has>=1):',mc)
modes=collections.Counter(m for r in res for m in r['modes']); print('command modes total',modes, 'cmds',sum(r['ncmd'] for r in res))
print('interval (background) ext:',sum(r['interval'] for r in res))
print('ext with args:',sum(1 for r in res if r['args']))
pt=collections.Counter(p for r in res for p in set(r['prefs'])); print('pref types', pt)
dep=collections.Counter(d for r in res for d in r['deps'] if not d.startswith('@raycast')); print('top deps',dep.most_common(40))
av=collections.Counter((r['apiver'] or '').lstrip('^~')[:4] for r in res); print('api ver',av.most_common(20))
tot=sum(r['downloads'] for r in res); print('total downloads',tot,'top100 share',sum(r['downloads'] for r in T100)/tot)
print('top 30:',[(r['dir'],r['downloads'],r['platforms'],r['flags']) for r in top[:30]])
