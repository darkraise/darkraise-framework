import json,sys,glob,os
d=sys.argv[1]
fs=sorted(glob.glob(d+'/*.jsonl')+glob.glob(d+'/*/subagents/**/*.jsonl',recursive=True),key=os.path.getmtime)[-60:]
for f in fs:
    first=None;types={};agent=None
    for l in open(f,encoding='utf8',errors='replace'):
        try:o=json.loads(l)
        except: continue
        if o.get('type')=='attachment':
            t=o['attachment'].get('type');types[t]=types.get(t,0)+1
        if first is None and o.get('type')=='assistant':
            m=o['message'];u=m.get('usage',{})
            first=(m.get('model'),u.get('input_tokens',0)+u.get('cache_read_input_tokens',0)+u.get('cache_creation_input_tokens',0))
    print(os.path.relpath(f,d)[-70:],first,{k:v for k,v in types.items() if 'mem' in k or 'rule' in k})
