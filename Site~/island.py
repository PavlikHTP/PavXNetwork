"""Original vector artwork for the interactive scene."""
import random, math
def draw():
    r=random.Random(44)
    parts=['''<svg class="art" viewBox="0 0 680 550" xmlns="http://www.w3.org/2000/svg" aria-hidden="true">
<defs>
<linearGradient id="sea" x2="0.6" y2="1"><stop stop-color="#177787"/><stop offset="1" stop-color="#0a384f"/></linearGradient>
<linearGradient id="grass" x2="0.35" y2="1"><stop stop-color="#a9db81"/><stop offset="1" stop-color="#4fbb8e"/></linearGradient>
<linearGradient id="beam"><stop stop-color="#fff5a4"/><stop offset="1" stop-color="#ffe886" stop-opacity="0"/></linearGradient>
<pattern id="grid" width="92" height="46" patternUnits="userSpaceOnUse"><path d="M0 23 46 0 92 23 46 46Z" stroke="#88efec" opacity=".19" fill="none"/></pattern>
<g id="fir"><path fill="#573e37" d="M-4 0v-29h8V0l-4 3Z"/><path fill="#10434a" d="M0 -95 25 -19 0 -7 -25 -19Z"/><path fill="#157264" d="M0 -95 0 -7 -25 -19Z"/><path fill="#0c5556" d="M0 -105 20 -41 0 -32 -20 -41Z"/><path fill="#219977" d="M0 -105 0 -32 -20 -41Z"/><path fill="#167369" d="M0 -113 14 -64 0 -57 -14 -64Z"/><path fill="#50c996" d="M0 -113 0 -57 -14 -64Z"/></g>
</defs>
<path d="M0 0H680V550H0Z" fill="url(#grid)" opacity=".55"/>
<path d="M26 318 338 470 654 318V342L338 499 26 342Z" fill="#072538"/>
<path d="M26 318 338 162 654 318 338 475Z" fill="url(#sea)" stroke="#45b7bc"/>
<path d="M26 318 338 162 654 318 338 475Z" fill="url(#grid)"/>''']
    add=parts.append
    def poly(pts,c):
        add('<polygon fill="'+c+'" points="'+' '.join('%d,%d'%p for p in pts)+'"/>')
    for _ in range(125):
        x,y=r.randint(34,640),r.randint(170,465)
        if abs(x-338)+abs(y-318)*2<284:
            add(f'<path d="M{x} {y}l12 -6" stroke="#8bf6eb" opacity=".48" stroke-width="2"/>')
    edge=[(96,275),(120,247),(169,232),(197,209),(260,204),(308,174),(383,179),(408,202),(478,221),(523,246),(514,276),(561,294),(519,319),(474,328),(445,354),(392,357),(356,378),(310,368),(266,340),(223,347),(182,327),(176,304),(119,302)]
    poly([(x+7,y+49) for x,y in edge],"#49bac0")
    poly([(x,y+45) for x,y in edge],"#abeee0")
    for a,b in zip(edge,edge[1:]+edge[:1]):
        x,y=a;u,v=b
        poly([a,b,(u,v+42),(x,y+42)],r.choice(['#2d4d5a','#315867','#3e6872','#203d50']))
        poly([a,(u,v+15),(x,y+40)],r.choice(['#335563','#49687b','#264459']))
        poly([a,b,(u,v+9),(x,y+9)],'#296753')
    poly(edge,'url(#grass)')
    add('<path d="M323 360 363 326 296 292 341 263 369 240" stroke="#e0ca91" stroke-width="17" fill="none"/>')
    for _ in range(65):
        x,y=r.randint(150,490),r.randint(218,345)
        if abs(x-320)+abs(y-277)*2<188:
            poly([(x,y),(x+9,y-4),(x+17,y),(x+8,y+4)],r.choice(['#73ce94','#96d485','#50b084']))
    def tree(x,y,s):
        add(f'<path d="M{x} {y}l{int(60*s)} -6 -37 14Z" fill="#184950" opacity=".45"/><use href="#fir" transform="translate({x} {y}) scale({s})"/>')
    for t in [(182,262,.84),(231,229,1.08),(274,224,.8),(133,272,.55),(208,275,1.18),(476,253,.92),(443,236,1.22),(506,303,.76),(475,308,.5),(155,290,.48)]:tree(*t)
    add('''<g id="tower">
<path fill="#386357" d="M323 239 430 214 479 232 376 263Z"/>
<path fill="#375164" d="M312 226 363 206 417 227V243L365 267 312 243Z"/>
<path fill="#ebddbd" d="M312 226 362 204 417 227 365 250Z"/>
<path fill="#fffae3" d="M340 106H388L404 225 365 242 325 225Z"/>
<path fill="#b9c9cd" d="M365 116 388 106 404 225 365 242Z"/>
<path fill="#fa6348" d="M335 146 365 159 393 146 398 179 365 194 331 179Z"/>
<path fill="#bc3840" d="M365 159 393 146 398 179 365 194Z"/>
<path fill="#233849" d="M343 232V207L355 212V237ZM378 140V125L384 122V137ZM378 212V197L384 194V209Z"/>
<path fill="#1a3444" d="M324 96 365 80 405 96V109L365 127 324 109Z"/>
<path fill="#537180" d="M324 96 365 80 405 96 365 113Z"/>
<path fill="#ffe991" stroke="#233948" stroke-width="4" d="M341 67H389V99L365 108 341 99Z"/>
<path stroke="#203845" stroke-width="4" d="M365 70V108M365 24V52"/>
<path fill="#ff7255" d="M333 69 365 40 397 69 365 81Z"/><path fill="#be3f43" d="M365 40 397 69 365 81Z"/>
<path id="light" fill="url(#beam)" d="M372 90 663 36V171Z"/></g>
<g id="house">
<path fill="#366958" d="M208 300 298 273 362 297 270 333Z"/>
<path fill="#fbdea6" d="M212 289 243 256 274 289 274 326 212 298Z"/>
<path fill="#bd714a" d="M274 289 323 263V301L274 326Z"/>
<path fill="#fb7252" d="M237 251 287 228 332 265 275 294Z"/>
<path fill="#843743" d="M203 284 238 251 275 294 275 303 238 265 203 294Z"/>
<path fill="#273946" d="M234 308V282L249 288V315ZM287 293 309 282V297L287 308Z"/>
<path fill="#ffc671" d="M290 295 306 287V295L290 303Z"/></g>''')
    for t in [(418,312,.88),(384,342,.65),(448,316,.55),(201,319,.69),(238,333,.39),(298,348,.43)]:tree(*t)
    add('''<g fill="none" stroke="#b89971" stroke-width="9"><path d="M334 372 407 408" stroke-dasharray="9 3" stroke-width="26"/></g>
<path d="M335 371 408 407" stroke="#6b5047" stroke-width="3" stroke-dasharray="2 10"/>
<g fill="#e1fffc"><path d="M506 101l13 3 12 -9 -12 14Z"/><path d="M541 121l9 1 11 -7 -11 11Z"/><path d="M160 114l10 3 12 -6 -12 10Z"/></g>
<defs>
<g id="avatar">
<circle r="23" fill="currentColor" opacity=".14"/>
<circle r="16" fill="currentColor" opacity=".38"/>
<circle r="16" stroke="currentColor" stroke-width="1.7" fill="none"/>
<path d="M0 -1.5H29V-6L43 0 29 6V1.5H0Z" fill="currentColor"/>
<circle r="3" fill="#fff"/>
</g></defs>
<g transform="translate(472 149)" color="#58ffcd">
<use href="#avatar" transform="rotate(151)"/>
<text class="nick" y="-31">PAVEL</text>
</g>
<g transform="translate(167 333)" color="#ffa174">
<g id="guest"><use href="#avatar" transform="rotate(-18)"/>
<text class="nick" y="-31">MIA</text></g>
</g>
</svg>''')
    return ''.join(parts)
