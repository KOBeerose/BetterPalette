import json,collections
S='/private/tmp/claude-502/-Users-tahaelghabi-Coding/8df67ae1-9217-4051-af7f-c40e70696311/scratchpad'
res=json.load(open(S+'/an/scan.json'))
vals=set(open(S+'/an/rc_values.txt').read().split())
legacy={'ListItem','ListSection','OpenAction','OpenInBrowserAction','OpenWithAction','PasteAction','PushAction','ShowInFinderAction','SubmitFormAction','TrashAction','CopyToClipboardAction','ToastStyle','ImageMask','AlertActionStyle','ActionPanelItem','ActionPanelSection','ActionPanelSubmenu','FormCheckbox','FormDatePicker','FormDropdown','FormDropdownItem','FormDropdownSection','FormSeparator','FormTagPicker','FormTagPickerItem','FormTextArea','FormTextField','allLocalStorageItems','clearLocalStorage','getLocalStorageItem','setLocalStorageItem','removeLocalStorageItem','copyTextToClipboard','pasteText','clearClipboard','preferences','randomId','render','useId','useActionPanel','specialKeys'}
core={'Tool','Grid','getFrontmostApplication','List','Detail','Form','ActionPanel','Action','Icon','Color','Image','Keyboard','showToast','Toast','getPreferenceValues','Clipboard','useNavigation','LocalStorage','Cache','open','showHUD','confirmAlert','Alert','environment','closeMainWindow','popToRoot','openExtensionPreferences','openCommandPreferences','LaunchType','PopToRootType','launchCommand','clearSearchBar','updateCommandMetadata','trash','showInFinder','captureException','captureMemorySnapshot','getApplications','getDefaultApplication'}|legacy
t2=core|{'getSelectedText','getSelectedFinderItems','OAuth','MenuBarExtra'}
t3=t2|{'AI','unstable_AI','useUnstableAI','BrowserExtension','WindowManagement','Tool'}
tiers={'MVP':(core,{'menubar','oauth','ai','browser_ext','selection','swift_import','rust_import','binary_assets'},False),
       'T2':(t2,{'ai','browser_ext','swift_import','rust_import','binary_assets'},True),
       'T3':(t3,{'swift_import','rust_import','binary_assets'},True),'T4':(t3,set(),True)}
macish={'applescript','swift_files','swift_import','applescript_files','mac_paths'}
def win_ok(r):
    p=r['platforms']
    if p: return 'Windows' in p
    return not (set(r['flags'])&macish)
def covered(r,tier,plat):
    names,badflags,interval_ok=tiers[tier]
    used={k for k in r['api'] if k in vals}
    if used-names: return False
    if set(r['flags'])&badflags: return False
    if r['interval'] and not interval_ok: return False
    if plat=='win' and not win_ok(r): return False
    if plat=='win' and 'applescript' in r['flags'] and not (r['platforms'] and 'Windows' in r['platforms']): return False
    if plat=='mac' and r['platforms'] and 'macOS' not in r['platforms']: return False
    return True
top=sorted(res,key=lambda r:-r['downloads'])
groups={'all':res,'top100':top[:100],'top500':top[:500]}
for plat in ['mac','win']:
  for g,grp in groups.items():
    tot=sum(r['downloads'] for r in grp) or 1
    out=[]
    for t in tiers:
        c=[r for r in grp if covered(r,t,plat)]
        out.append(f"{t}: {len(c)}/{len(grp)} ({100*len(c)/len(grp):.0f}%, dl-weighted {100*sum(r['downloads'] for r in c)/tot:.0f}%)")
    print(plat,g,' | '.join(out))
# why top100 not covered at T3 on mac
print('\nTop100 blockers MVP mac:')
bl=collections.Counter()
for r in top[:100]:
    if not covered(r,'MVP','mac'):
        names,badflags,_=tiers['MVP']
        why=[k for k in r['api'] if k in vals and k not in names]+[f for f in r['flags'] if f in badflags]
        bl.update(why); print(' ',r['dir'],why)
print(bl)
# windows eligibility
print('\nwin eligible all:',sum(win_ok(r) for r in res),'top100:',sum(win_ok(r) for r in top[:100]))
# unknown value exports used
u=collections.Counter(k for r in res for k in r['api'] if k in vals and k not in t3); print('uncovered by T3',u)
# per-feature counts (ext level) for a table
def cnt(pred,grp=res): return sum(1 for r in grp if pred(r))
feat={
 'List':lambda r:'List' in r['api'],'Grid':lambda r:'Grid' in r['api'],'Detail':lambda r:'Detail' in r['api'],'Form':lambda r:'Form' in r['api'],
 'MenuBarExtra':lambda r:'MenuBarExtra' in r['api'],'OAuth (api or utils)':lambda r:'oauth' in r['flags'],
 'AI (AI.ask/useAI)':lambda r:'ai' in r['flags'],'AI tools (manifest)':lambda r:r['tools']>0,'BrowserExtension':lambda r:'browser_ext' in r['flags'],
 'getSelectedText/FinderItems':lambda r:'selection' in r['flags'],'runAppleScript/osascript':lambda r:'applescript' in r['flags'],
 'swift: import':lambda r:'swift_import' in r['flags'],'rust: import':lambda r:'rust_import' in r['flags'],'.swift files':lambda r:'swift_files' in r['flags'],
 'child_process/execa':lambda r:'child_process' in r['flags'],'runPowerShellScript':lambda r:'powershell' in r['flags'],'SQLite':lambda r:'sqlite' in r['flags'],
 'background interval':lambda r:r['interval'],'command arguments':lambda r:r['args']>0,'binary assets':lambda r:'binary_assets' in r['flags'],
 'hardcoded mac paths':lambda r:'mac_paths' in r['flags'],'@raycast/utils':lambda r:bool(r['utils']),'no-view cmd':lambda r:'no-view' in r['modes'],
}
print()
for k,f in feat.items():
    a=cnt(f); b=cnt(f,top[:100])
    print(f"| {k} | {a} ({100*a/len(res):.1f}%) | {b} |")

print('\nTOP25')
def tier_of(r,plat):
    for t in ['MVP','T2','T3','T4']:
        if covered(r,t,plat): return t
    return '-'
for i,r in enumerate(top[:25],1):
    p='+'.join(x[:3] for x in (r['platforms'] or ['(none)']))
    fl=[f for f in r['flags'] if f in ('menubar','oauth','ai','browser_ext','selection','applescript','swift_import','rust_import','binary_assets','child_process')]
    print(f"| {i} | {r['dir']} | {r['downloads']//1000}k | {p} | {tier_of(r,'mac')} | {tier_of(r,'win')} | {', '.join(fl)} |")
