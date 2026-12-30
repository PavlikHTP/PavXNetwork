from pathlib import Path
import json,shutil,re,markdown
from html import escape as E
from island import draw

src=Path(__file__).resolve().parent
out=src.parent/'Build~'/'pages'/'PavXNetwork'
base='https://pavlikhtp.github.io/PavXNetwork/'
git='https://github.com/PavlikHTP/PavXNetwork'
def read(file):
    return (src.parent/file).read_text(encoding='utf8')

package=json.loads(read('package.json'))
version=package['version']
unity=package['unity']
unity_label=unity.replace('6000.', '6.')
keys=set(re.findall(r'"PavX-(\d+)"', read('Editor/PavXNetworkCore.cs')))
if len(keys)!=1:
    raise ValueError('Check the scene protocol in PavXNetworkCore.cs')
protocol=keys.pop()
changelog=read('CHANGELOG.md')
versions=re.findall(r'^## (\d+\.\d+\.\d+(?:-[\w.-]+)?)\s*$',changelog,re.M)
if not versions or versions[0]!=version or len(set(versions))!=len(versions):
    raise ValueError(f'Expected unique CHANGELOG.md releases starting with {version}')
readme=read('README.md')
for value in (f'### Install PavX {version}\n',f'Scene protocol **{protocol}**',
              *(git+'.git#v'+version+ext+'\n' for ext in ('','-external'))):
    if value not in readme:
        raise ValueError(f'Update README.md to include {value!r}')
if f'In {version} (scene protocol {protocol})' not in read('Documentation~/index.md'):
    raise ValueError('Update version and scene protocol in Documentation~/index.md')

def lines(name):
    rows=[s.split('|') for s in read('Site~/'+name+'.txt').splitlines()]
    columns={'labels':41,'releases':8}.get(name,7)
    for num,row in enumerate(rows,1):
        if len(row)!=columns or not all(x.strip() for x in row):
            raise ValueError(f'{name}.txt line {num} needs {columns} non-empty fields')
    return rows

langs=lines('labels')
if [row[0] for row in langs]!=['en','ru','zh-CN','ja','ko','es','pt-BR']:
    raise ValueError('Unexpected translation order')
guide=lines('guide')+lines('extra')
if len(guide)!=21 or not all(unity in text for text in guide[0]):
    raise ValueError('Check translated guide and minimum Unity version')
releases=lines('releases')
if [row[0] for row in releases]!=versions:
    raise ValueError(f'Add seven localized summaries to Site~/releases.txt in CHANGELOG.md order: {versions}')
slugs=['','features','install','docs','unity-multiplayer-editor','terrain-collaboration','prefab-collaboration','compare','faq','changelog']
def path(lang,i):
    return ('' if lang=='en' else lang.lower()+'/')+(slugs[i]+'/' if i else '')
def write(name,s):
    p=out/name
    p.parent.mkdir(parents=True,exist_ok=True)
    p.write_text(s,encoding='utf8')
shutil.copytree(src/'assets',out/'assets',dirs_exist_ok=True)
urls=[]
logo='<svg viewBox="0 0 42 40" width="36" height="36" xmlns="http://www.w3.org/2000/svg"><path fill="#56f4c2" d="M1 4h26L15 25H1L13 12H1ZM29 4h12L29 24l8 12H24l-7-11Z"/></svg>'
write('assets/icon.svg',logo)
art=draw()
def page(n,t,i):
    lang=t[0]
    route=path(lang,i)
    root='../'*route.count('/')
    assets=root+'assets/'
    url=base+route
    urls.append(url)
    labels=t[2:12]
    def link(k,label='',cl=''):
        p=path(lang,k)
        href=root+p or './'
        return f'<a class="{cl}" href="{href}"'+(' aria-current="page"' if k==i else '')+'>'+E(label or labels[k])+'</a>'
    g=[row[n] for row in guide]
    title=labels[i]
    if i==7:title='PavX · TeamForge · Scene Fusion'
    desc=[t[14],g[17],g[0],g[1],g[4],g[7],g[9],g[14],t[27]+' '+t[28]+' '+t[29],releases[0][n+1]][i]
    seo=(t[37] if not i else title)+' | PavX Network · Unity '+(unity_label if not i else t[37])
    if i==9:seo=title+' | PavX Network '+version
    if i==7:seo=title+' | Unity '+labels[i]
    if i==4:seo=labels[i]+' | Unity Edit Mode · PavX Network'
    if i!=9:seo+=' · v'+version
    alternate=''.join(f'<link rel="alternate" hreflang="{l[0]}" href="{base+path(l[0],i)}">' for l in langs)+f'<link rel="alternate" hreflang="x-default" href="{base+path("en",i)}">'
    options=''.join(f'<a lang="{l[0]}" href="{root+path(l[0],i) or './'}"'+(' aria-current="page"' if l==t else '')+'>'+l[1]+'</a>' for l in langs)
    schema={'@context':'https://schema.org','@type':'WebPage','url':url,'name':seo,'description':desc,'inLanguage':lang}
    if not i:schema.update(mainEntity={'@type':'SoftwareApplication','name':'PavX Network','softwareVersion':version,'applicationCategory':'DeveloperApplication','softwareRequirements':f'Unity {unity}+','license':git+'/blob/main/LICENSE.md','downloadUrl':git+'/releases/tag/v'+version,'description':desc})
    if i==8:
        schema.update({'@type':'FAQPage','mainEntity':[{'@type':'Question','name':t[h],'acceptedAnswer':{'@type':'Answer','text':g[j]}} for h,j in [(27,4),(28,2),(30,19),(29,13)]]})
    verification='<meta name="google-site-verification" content="zAbWMQUWPoKvZPcOpUICPYDh_GVhvAqUlpndUOl5GT0" />' if not route else ''
    head=f'''<!doctype html><html lang="{lang}"><head><meta charset="utf-8">{verification}<meta name="viewport" content="width=device-width, initial-scale=1"><title>{seo}</title><meta name="description" content="{E(desc)}"><link rel="canonical" href="{url}">{alternate}
<meta property="og:title" content="{seo}"><meta property="og:description" content="{E(desc)}"><meta property="og:type" content="website"><meta property="og:url" content="{url}"><meta property="og:image" content="{base}assets/social.png"><meta name="twitter:card" content="summary_large_image">
<link rel="icon" href="{assets}icon.svg"><link rel="stylesheet" href="{assets}site.css"><script defer src="{assets}site.js"></script><script type="application/ld+json">{json.dumps(schema,ensure_ascii=False)}</script></head><body>
<header><div class="wrap bar"><a class="brand" href="{root+path(lang,0) or './'}">{logo}PavX</a><nav>{''.join(link(k) for k in [1,3,7,9])}</nav>
<details><summary aria-label="{t[26]}">◎ {lang.upper()} ⌄</summary><div>{options}</div></details><a class="git" href="{git}">GitHub ↗</a></div></header>'''
    footer=f'''<footer class="wrap"><div>{''.join(link(k) for k in range(10))}</div><div><a href="{git}/blob/main/LICENSE.md">{t[25]} ↗</a><a href="{git}/issues">{t[35]} ↗</a><a href="{git}">GitHub ↗</a></div></footer></body></html>'''
    primary=link(2,t[15]+'  ↗','primary')
    def cards(ids):
        return '<div class="cards">'+''.join(f'<a href="{root+path(lang,k)}"><small>0{k}   ↗</small><h3>{labels[k]}</h3><p>{E(g[j])}</p></a>' for k,j in ids)+'</div>'
    if not i:
        body=f'''<main class="wrap"><section class="hero"><div><a class="badge" href="{root+path(lang,9)}"><b></b> v{version} &nbsp; / &nbsp; Unity {unity_label}+</a>
<h1>{t[12]}<br><em>{t[13]}</em></h1><p>{desc}</p><div class="actions">{primary}<a class="secondary" href="#demo">▷ &nbsp;{t[16]}</a></div></div>
<div class="scene">{art}
<div class="switch"><button id="move" aria-pressed="false">✥ &nbsp;{t[18]}</button><button id="shine" aria-pressed="true">☼ &nbsp;{t[19]}</button></div><small>{t[17]}</small></div></section>
<section class="block"><small>PavX / 01</small><h2>{t[3]}</h2>{cards([(4,4),(5,7),(6,9)])}</section>
<section id="demo" class="block"><small>PavX / 02</small><h2 id="demo-title">{t[20]}</h2><video aria-labelledby="demo-title" aria-describedby="demo-caption" width="2560" height="1760" controls playsinline preload="none" poster="{assets}demo.jpg" src="{assets}demo.mp4"></video><p id="demo-caption">{E(g[18])}</p>{primary}</section></main>'''
    else:
        def section(h,j):
            return f'<h2>{E(h)}</h2><p>{E(g[j])}</p>'
        def repo(ext):
            u=git+'.git#v'+version+ext
            return f'<h2>{"External" if ext else "Default"}</h2><div class="copy"><code>{u}</code><button data-done="{t[22]}">{t[21]}</button></div>'
        def ref(u,name):
            return f'<a class="ref" href="{u}">{name} ↗</a>'
        content={
        1:section(t[37],4)+section('Live Preview',20)+section('Host migration',19)+section('Collaborative Project',5)+section('Chat · Opus',11)+section('Undo / Redo',17)+section('Recovery',12)+cards([(5,7),(6,9)]),
        2:section(t[36],0)+repo('')+repo('-external')+section(t[33],1)+section(t[25],13)+ref(git+'/blob/main/LICENSE.md',t[32]),
        3:section(t[38],1)+section(t[39],2)+section(t[40],3)+section('Host migration',19)+section('Live Preview',20)+section('Assets · Packages · ProjectSettings',6)+section('Chat',11)+section('Undo / Redo',17)+section('Recovery',12)+ref(git+'/blob/v'+version+'/Documentation~/index.md',t[24])+cards([(4,4),(5,7),(6,9)]),
        4:section('Scene Only',4)+section('Collaborative Project',5)+section('Git · .pavxignore',6)+section(t[39],2)+section(t[40],3),
        5:section('TerrainData',7)+section('Terrain ready',8)+section('Recovery',12),
        6:section('Share Prefab',9)+section('Save shared prefab',10)+section('Git',6),
        7:f'<p>{g[14]}</p>'+section('PavX Network',5)+f'<p>{g[13]}</p>'+ref(git,t[32])+section('TeamForge',15)+ref('https://eun-si123.github.io/teamforge-unity-collab/','TeamForge')+section('Scene Fusion',16)+ref('https://www.kinematicsoup.com/pricing/','KinematicSoup'),
        8:''.join(section(t[h],j) for h,j in [(27,4),(28,2),(30,19),(29,13)])+section('Recovery',12)+ref(git+'/issues',t[35]),
        9:''.join(f'<h2>v{v}</h2><p>{E(translations[n])}</p>'+ref(git+'/releases/tag/v'+v,'GitHub') for v,*translations in releases)+ref(git+'/blob/main/CHANGELOG.md','CHANGELOG.md')
        }[i]
        if i in (3,9):
            anchor='manual' if i==3 else 'history'
            content=content.replace(git+'/blob/v'+version+'/Documentation~/index.md','#manual' if lang=='en' else root+'docs/#manual')
            if lang=='en':
                doc='Documentation~/index.md' if i==3 else 'CHANGELOG.md'
                raw=(src.parent/doc).read_text(encoding='utf8')
                raw=raw.split('\n',1)[1].replace('> [!WARNING]','>').replace('> [!IMPORTANT]','>')
                raw=raw.replace('../README.md',base).replace('../Tests~/README.md',git+'/blob/main/Tests~/README.md').replace('../CHANGELOG.md',base+'changelog/')
                if i==9:raw=raw[raw.index('## '+version):].replace('](Tests~/README.md',']('+git+'/blob/main/Tests~/README.md')
                md=markdown.Markdown(extensions=['tables','fenced_code','toc'])
                html=md.convert(raw)
                content+=f'<section id="{anchor}" class="manual"><h2>{"User guide" if i==3 else "Release archive"}</h2>{md.toc}{html}</section>'
        body=f'''<main class="wrap layout"><aside>{''.join(link(k) for k in [0,2,3,1,4,5,6,7,8,9])}</aside><article><small>PavX Network / v{version}</small><h1>{title}</h1>{content}<div class="actions">{link(3 if i==2 else 2,t[5]+' →' if i==2 else t[15]+' →','primary')}</div></article></main>'''
    write(route+'index.html',head+body+footer)

for n,t in enumerate(langs):
    for i in range(len(slugs)):page(n,t,i)
write('sitemap.xml','<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">'+''.join('<url><loc>'+u+'</loc></url>' for u in urls)+'</urlset>')
write('robots.txt','User-agent: *\nAllow: /\nSitemap: '+base+'sitemap.xml\n')
write('llms.txt',f"""# PavX Network

> Unity Editor collaboration in Edit Mode. Version {version}, Unity {unity}+, scene protocol {protocol}. Noncommercial source-sharing license. Commercial use requires permission.

Host and guests use matching builds on a trusted LAN or VPN. Host migration requires all guests to opt in and a reachable backup. Automatic recovery needs a majority of the original group. Two editors can transfer manually. Live Preview shares supported animation, Timeline, particle, audio and VFX playback. Back up files before syncing. Voice is Windows-only.

## Guides
"""+''.join(f'- [{langs[0][i+2]}]({base+path("en",i)})\n' for i in range(10))+f'- [Source]({git})\n- [License]({git}/blob/main/LICENSE.md)\n- [Full manual]({git}/blob/main/Documentation~/index.md)\n\n## Languages\n'+''.join(f'- [{l[1]}]({base+path(l[0],0)})\n' for l in langs))
for file in out.rglob('*.html'):
    for href in re.findall('(?:href|src)="([^"]*)"',file.read_text(encoding='utf8')):
        if href.startswith(('https:', '#')): continue
        target=file.parent/href.split('#')[0]
        assert (target/'index.html' if target.is_dir() else target).is_file(),(file,href)
print(len(urls),'pages generated',out)
