"""README motion SVGs for sat-pentest/fpproxy-manager. SMIL only (GitHub camo freezes CSS animation), no external resources.
Writes docs/assets/{hero,divider,flow,states}.svg into the repo given as argv[1]."""
import math, os, random, sys

OUT = os.path.join(sys.argv[1], "docs", "assets")
os.makedirs(OUT, exist_ok=True)
LIME, CYAN, VIOLET, AMBER, CORAL, GREY = "#C8F55A", "#5CD6FF", "#A98BFF", "#FFB547", "#FF6B6B", "#7D8594"
BG, TX, TX2, MUT = "#07080B", "#ECEEF3", "#C3C8D2", "#868E9E"
MONO = "ui-monospace,SFMono-Regular,Menlo,Consolas,monospace"
SANS = "system-ui,-apple-system,'Segoe UI','Malgun Gothic','Apple SD Gothic Neo',Roboto,sans-serif"


def write(name, s):
    p = os.path.join(OUT, name)
    open(p, "w", encoding="utf-8", newline="\n").write(s)
    print(p, len(s))


def mesh(rnd, x0, y0, x1, y1, n, L, lit_at=None, lit_r=90, lit_dur=4.0, lit_begin=0.0, op=1.0):
    """Static plexus mesh (nodes + proximity lines) with a lime flash around lit_at, like the app's host hit."""
    nd = [(rnd.uniform(x0, x1), rnd.uniform(y0, y1)) for _ in range(n)]
    out = []
    for i in range(n):
        for j in range(i + 1, n):
            (ax, ay), (bx, by) = nd[i], nd[j]
            d = math.hypot(ax - bx, ay - by)
            if d < L:
                a = (1 - d / L) * .30 * op
                out.append(f'<line x1="{ax:.1f}" y1="{ay:.1f}" x2="{bx:.1f}" y2="{by:.1f}" stroke="#CDD6E4" stroke-opacity="{a:.3f}"/>')
                if lit_at and math.hypot((ax + bx) / 2 - lit_at[0], (ay + by) / 2 - lit_at[1]) < lit_r:
                    out.append(f'<line x1="{ax:.1f}" y1="{ay:.1f}" x2="{bx:.1f}" y2="{by:.1f}" stroke="{LIME}" stroke-opacity="0">'
                               f'<animate attributeName="stroke-opacity" values="0;0;.85;0;0" keyTimes="0;.5;.56;.9;1" dur="{lit_dur}s" begin="{lit_begin}s" repeatCount="indefinite"/></line>')
    for k, (x, y) in enumerate(nd):
        lit = lit_at and math.hypot(x - lit_at[0], y - lit_at[1]) < lit_r
        tw = f'<animate attributeName="opacity" values="1;.35;1" dur="{3 + k % 5}s" begin="-{k % 7 * .6:.1f}s" repeatCount="indefinite"/>' if k % 3 == 0 else ""
        out.append(f'<circle cx="{x:.1f}" cy="{y:.1f}" r="1.7" fill="#D2DAE8" fill-opacity="{.6 * op:.2f}">{tw}</circle>')
        if lit:
            out.append(f'<circle cx="{x:.1f}" cy="{y:.1f}" r="1.7" fill="{LIME}" opacity="0">'
                       f'<animate attributeName="opacity" values="0;0;1;0;0" keyTimes="0;.5;.56;.9;1" dur="{lit_dur}s" begin="{lit_begin}s" repeatCount="indefinite"/>'
                       f'<animate attributeName="r" values="1.7;1.7;3.4;1.7;1.7" keyTimes="0;.5;.56;.9;1" dur="{lit_dur}s" begin="{lit_begin}s" repeatCount="indefinite"/></circle>')
    return "\n".join(out)


def nebula(w, h, k=1.0):
    return f'''<g filter="url(#neb)">
    <ellipse cx="{w*.18:.0f}" cy="{h*.15:.0f}" rx="{w*.27:.0f}" ry="{h*.6:.0f}" fill="{LIME}" fill-opacity="{.20*k:.2f}">
      <animateTransform attributeName="transform" type="translate" values="0,0; {w*.08:.0f},{h*.14:.0f}; {-w*.03:.0f},{h*.08:.0f}; 0,0" dur="26s" repeatCount="indefinite"/></ellipse>
    <ellipse cx="{w*.82:.0f}" cy="{h*.2:.0f}" rx="{w*.24:.0f}" ry="{h*.55:.0f}" fill="{CYAN}" fill-opacity="{.16*k:.2f}">
      <animateTransform attributeName="transform" type="translate" values="0,0; {-w*.07:.0f},{h*.15:.0f}; {w*.04:.0f},{-h*.05:.0f}; 0,0" dur="31s" repeatCount="indefinite"/></ellipse>
    <ellipse cx="{w*.6:.0f}" cy="{h*1.02:.0f}" rx="{w*.28:.0f}" ry="{h*.5:.0f}" fill="{VIOLET}" fill-opacity="{.15*k:.2f}">
      <animateTransform attributeName="transform" type="translate" values="0,0; {w*.05:.0f},{-h*.12:.0f}; {-w*.06:.0f},{h*.04:.0f}; 0,0" dur="28s" repeatCount="indefinite"/></ellipse>
  </g>'''


def comet(path_id, dur, begin, color, n=6, lag=.05, r0=3.2):
    """Head + fading tail riding a path (the app's packet comet)."""
    out = [f'<circle r="7" fill="{color}" opacity=".22"><animateMotion dur="{dur}s" begin="{begin}s" repeatCount="indefinite" keyPoints="0;1" keyTimes="0;1" calcMode="spline" keySplines=".45 0 .55 1"><mpath xlink:href="#{path_id}"/></animateMotion></circle>']
    for i in range(n):
        out.append(f'<circle r="{r0 - i * .38:.2f}" fill="{color}" opacity="{1 - i / n:.2f}"><animateMotion dur="{dur}s" begin="{begin - i * lag:.2f}s" repeatCount="indefinite" keyPoints="0;1" keyTimes="0;1" calcMode="spline" keySplines=".45 0 .55 1"><mpath xlink:href="#{path_id}"/></animateMotion></circle>')
    return "\n".join(out)


DEFS = f'''<filter id="neb" x="-50%" y="-50%" width="200%" height="200%"><feGaussianBlur stdDeviation="55"/></filter>
    <filter id="glow" x="-60%" y="-60%" width="220%" height="220%"><feGaussianBlur stdDeviation="3" result="b"/><feMerge><feMergeNode in="b"/><feMergeNode in="SourceGraphic"/></feMerge></filter>
    <filter id="dot" x="-250%" y="-250%" width="600%" height="600%"><feGaussianBlur stdDeviation="2.2" result="b"/><feMerge><feMergeNode in="b"/><feMergeNode in="b"/><feMergeNode in="SourceGraphic"/></feMerge></filter>'''


def orb(cx, cy, label=True, color=LIME):
    rings = "".join(f'<circle cx="{cx}" cy="{cy}" r="24" fill="none" stroke="{color}" stroke-width="1.2" opacity="0">'
                    f'<animate attributeName="r" values="24;56" dur="2.6s" begin="{b}s" repeatCount="indefinite"/>'
                    f'<animate attributeName="opacity" values=".7;0" dur="2.6s" begin="{b}s" repeatCount="indefinite"/></circle>' for b in (0, 1.3))
    lab = (f'<text x="{cx}" y="{cy + 50}" text-anchor="middle" font-family="{MONO}" font-size="11.5" fill="{TX2}">impersonate-proxy</text>'
           f'<text x="{cx}" y="{cy + 66}" text-anchor="middle" font-family="{MONO}" font-size="10.5" fill="{MUT}">:8090 · chrome</text>') if label else ""
    return f'''<circle cx="{cx}" cy="{cy}" r="46" fill="{color}" opacity=".10" filter="url(#dot)"/>
  {rings}
  <circle cx="{cx}" cy="{cy}" r="31" fill="none" stroke="{color}" stroke-opacity=".5" stroke-dasharray="3 7">
    <animateTransform attributeName="transform" type="rotate" values="0 {cx} {cy};360 {cx} {cy}" dur="14s" repeatCount="indefinite"/></circle>
  <circle cx="{cx}" cy="{cy}" r="24" fill="#090B0E" stroke="#ffffff" stroke-opacity=".16"/>
  <circle cx="{cx}" cy="{cy}" r="8.5" fill="{color}" filter="url(#glow)"><animate attributeName="r" values="8.5;10.5;8.5" dur="3.2s" repeatCount="indefinite"/></circle>
  {lab}'''


# ------------------------------------------------------------------ hero
def hero():
    W, H = 1200, 340
    rnd = random.Random(7)
    burp, hub = (690, 170), (880, 170)
    hosts = [(1040, 96), (1040, 170), (1040, 244)]
    names = ["shop.example.com", "api.example.com", "cdn.example.net"]
    paths = [f'<path id="h{i}" d="M{burp[0]+70},{burp[1]} L{hub[0]-30},{hub[1]} M{hub[0]+30},{hub[1]} C{hub[0]+80},{hub[1]} {hub[0]+80},{y} {x-8},{y}"/>' for i, (x, y) in enumerate(hosts)]
    # one continuous track per host (burp → hub → host) for the comets
    tracks = [f'<path id="t{i}" d="M{burp[0]+70},{burp[1]} L{hub[0]},{hub[1]} C{hub[0]+80},{hub[1]} {hub[0]+80},{y} {x},{y}"/>' for i, (x, y) in enumerate(hosts)]
    base = "".join(f'<path d="M{hub[0]+30},{hub[1]} C{hub[0]+80},{hub[1]} {hub[0]+80},{y} {x-6},{y}" fill="none" stroke="#ffffff" stroke-opacity=".10" stroke-width="{w}"/>'
                   f'<path d="M{hub[0]+30},{hub[1]} C{hub[0]+80},{hub[1]} {hub[0]+80},{y} {x-6},{y}" fill="none" stroke="{CYAN}" stroke-opacity=".55" stroke-width="{w}" stroke-dasharray="2 10" stroke-linecap="round">'
                   f'<animate attributeName="stroke-dashoffset" values="0;-24" dur="1.1s" repeatCount="indefinite"/></path>' for (x, y), w in zip(hosts, (3.2, 2.2, 1.4)))
    hostg = "".join(f'<circle cx="{x}" cy="{y}" r="4" fill="{TX2}"/>'
                    f'<circle cx="{x}" cy="{y}" r="4" fill="none" stroke="{CYAN}" opacity="0"><animate attributeName="r" values="4;11" dur="3.6s" begin="{i*.7}s" repeatCount="indefinite"/><animate attributeName="opacity" values=".6;0" dur="3.6s" begin="{i*.7}s" repeatCount="indefinite"/></circle>'
                    f'<text x="{x+12}" y="{y+1}" font-family="{MONO}" font-size="11.5" fill="{TX2}">{n}</text>'
                    f'<text x="{x+12}" y="{y+15}" font-family="{MONO}" font-size="10" fill="{MUT}">{c} conn</text>' for i, ((x, y), n, c) in enumerate(zip(hosts, names, (32, 18, 4))))
    comets = "\n".join(comet(f"t{i}", 2.4, -b, CYAN) for i, b in ((0, 0), (1, 1.1), (0, 1.7), (2, .5)))
    typed = []
    lines = [("Burp → Chrome TLS · H2 fingerprint", 330), ("JA4 t13d4913h2 → t13d1516h2 · 403 → 200", 410), ("watchdog · tray · CLI · single exe", 340)]
    for i, (t, w) in enumerate(lines):
        a, b = i / 3, (i + 1) / 3
        kt = f"0;{a:.4f};{a + .09:.4f};{b - .03:.4f};{b - .01:.4f};1"
        typed.append(f'<clipPath id="ty{i}"><rect x="98" y="224" width="{w}" height="24"><animate attributeName="width" values="0;0;{w};{w};0;0" keyTimes="{kt}" dur="15s" repeatCount="indefinite"/></rect></clipPath>')
    tdefs = "\n".join(typed)
    ttext = "\n".join(f'<text x="98" y="241" clip-path="url(#ty{i})" font-family="{MONO}" font-size="15" fill="{TX2}" textLength="{w}" lengthAdjust="spacingAndGlyphs">{t}</text>' for i, (t, w) in enumerate(lines))
    caret = (f'<rect x="98" y="227" width="8" height="17" fill="{LIME}">'
             f'<animate attributeName="opacity" values="1;0;1" dur="1s" calcMode="discrete" repeatCount="indefinite"/>'
             + "".join(f'<animate attributeName="x" values="98;98;{98 + w};{98 + w};98;98" keyTimes="0;{i/3:.4f};{i/3 + .09:.4f};{(i+1)/3 - .03:.4f};{(i+1)/3 - .01:.4f};1" dur="15s" repeatCount="indefinite" additive="sum" accumulate="none"/>' for i, (_, w) in enumerate(lines[:1]))
             + '</rect>')
    # the caret follows the active line: one discrete x track for the three phases
    xs, kts = [], []
    for i, (_, w) in enumerate(lines):
        a, b = i / 3, (i + 1) / 3
        xs += [98, 98 + w, 98 + w, 98]; kts += [a, a + .09, b - .03, b - .01]
    caret = (f'<rect y="227" width="8" height="17" fill="{LIME}" x="98">'
             f'<animate attributeName="x" values="{";".join(str(x) for x in xs)};98" keyTimes="{";".join(f"{k:.4f}" for k in kts)};1" dur="15s" repeatCount="indefinite"/>'
             f'<animate attributeName="opacity" values="1;0" dur="1s" calcMode="discrete" repeatCount="indefinite"/></rect>')
    s = f'''<svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" viewBox="0 0 {W} {H}" width="{W}" height="{H}" role="img" aria-label="FpProxyManager — impersonate-proxy manager">
  <title>FpProxyManager — impersonate-proxy manager</title>
  <defs>
    {DEFS}
    <linearGradient id="shimmer" gradientUnits="userSpaceOnUse" x1="-420" y1="0" x2="-120" y2="0">
      <stop offset="0%" stop-color="{LIME}"/><stop offset="45%" stop-color="#F6FFE0"/><stop offset="55%" stop-color="#F6FFE0"/><stop offset="100%" stop-color="{LIME}"/>
      <animate attributeName="x1" values="-420;-420;900" keyTimes="0;.45;1" dur="4.8s" repeatCount="indefinite"/>
      <animate attributeName="x2" values="-120;-120;1200" keyTimes="0;.45;1" dur="4.8s" repeatCount="indefinite"/>
    </linearGradient>
    <linearGradient id="rule" gradientUnits="userSpaceOnUse" x1="96" y1="0" x2="560" y2="0">
      <stop offset="0%" stop-color="{LIME}" stop-opacity=".7"/><stop offset="60%" stop-color="{CYAN}" stop-opacity=".45"/><stop offset="100%" stop-color="{VIOLET}" stop-opacity="0"/>
    </linearGradient>
    <linearGradient id="meshFade" x1="0" y1="0" x2="1" y2="0"><stop offset="0" stop-color="#fff" stop-opacity="0"/><stop offset=".25" stop-color="#fff" stop-opacity="1"/><stop offset="1" stop-color="#fff" stop-opacity="1"/></linearGradient>
    <mask id="meshMask"><rect width="{W}" height="{H}" fill="url(#meshFade)"/></mask>
    <clipPath id="card"><rect width="{W}" height="{H}" rx="14"/></clipPath>
    {"".join(tracks)}
    {tdefs}
  </defs>
  <rect width="{W}" height="{H}" rx="14" fill="{BG}"/>
  <g clip-path="url(#card)">
    {nebula(W, H)}
    <g mask="url(#meshMask)">
      <g><animateTransform attributeName="transform" type="translate" values="0,0;-10,6;6,-4;0,0" dur="30s" repeatCount="indefinite"/>
      {mesh(rnd, 560, 10, 1195, 330, 62, 92, lit_at=hosts[0], lit_dur=2.4, lit_begin=-0.3)}
      </g>
    </g>
  </g>

  <!-- copy -->
  <text x="98" y="86" font-family="{MONO}" font-size="12.5" letter-spacing="4" fill="{CYAN}" fill-opacity=".92">IMPERSONATE-PROXY · 127.0.0.1:8090</text>
  <text x="96" y="168" font-family="{SANS}" font-size="60" font-weight="800" letter-spacing="-1.6" fill="url(#shimmer)" filter="url(#glow)">FpProxyManager</text>
  <rect x="98" y="192" width="452" height="1.5" fill="url(#rule)"/>
  {ttext}
  {caret}
  <g transform="translate(98,276)">
    <rect width="132" height="26" rx="13" fill="#ffffff" fill-opacity=".04" stroke="#ffffff" stroke-opacity=".1"/>
    <circle cx="15" cy="13" r="4" fill="{LIME}"><animate attributeName="opacity" values="1;.3;1" dur="2s" repeatCount="indefinite"/></circle>
    <text x="27" y="17.5" font-family="{MONO}" font-size="11" letter-spacing="1.2" fill="{TX2}">v1.0 · 2026.12</text>
    <rect x="142" width="104" height="26" rx="13" fill="{LIME}" fill-opacity=".12" stroke="{LIME}" stroke-opacity=".4"/>
    <text x="194" y="17.5" text-anchor="middle" font-family="{MONO}" font-size="11" font-weight="700" letter-spacing="1.5" fill="{LIME}">RUNNING</text>
  </g>

  <!-- mini flow -->
  <rect x="{burp[0]-40}" y="{burp[1]-23}" width="110" height="46" rx="10" fill="#090B0E" stroke="#ffffff" stroke-opacity=".16"/>
  <text x="{burp[0]-27}" y="{burp[1]-3}" font-family="{SANS}" font-size="12.5" font-weight="600" fill="{TX}">Burp Suite</text>
  <text x="{burp[0]-27}" y="{burp[1]+13}" font-family="{MONO}" font-size="10" fill="{MUT}">upstream rule</text>
  <path d="M{burp[0]+70},{burp[1]} L{hub[0]-30},{hub[1]}" fill="none" stroke="#ffffff" stroke-opacity=".1" stroke-width="1.5"/>
  <path d="M{burp[0]+70},{burp[1]} L{hub[0]-30},{hub[1]}" fill="none" stroke="{CYAN}" stroke-opacity=".55" stroke-width="1.5" stroke-dasharray="2 10" stroke-linecap="round"><animate attributeName="stroke-dashoffset" values="0;-24" dur="1.1s" repeatCount="indefinite"/></path>
  {base}
  {orb(*hub)}
  {hostg}
  {comets}
  <rect x=".5" y=".5" width="{W-1}" height="{H-1}" rx="14" fill="none" stroke="#ffffff" stroke-opacity=".08"/>
</svg>
'''
    write("hero.svg", s)


# ------------------------------------------------------------------ divider
def divider():
    write("divider.svg", f'''<svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" viewBox="0 0 1200 10" width="1200" height="10" role="presentation">
  <defs>
    <linearGradient id="base" gradientUnits="userSpaceOnUse" x1="0" y1="0" x2="1200" y2="0">
      <stop offset="0%" stop-color="{LIME}" stop-opacity="0"/><stop offset="22%" stop-color="{LIME}" stop-opacity=".34"/>
      <stop offset="55%" stop-color="{CYAN}" stop-opacity=".30"/><stop offset="84%" stop-color="{VIOLET}" stop-opacity=".26"/><stop offset="100%" stop-color="{VIOLET}" stop-opacity="0"/>
    </linearGradient>
    <linearGradient id="pulse" gradientUnits="userSpaceOnUse" x1="-300" y1="0" x2="-80" y2="0">
      <stop offset="0%" stop-color="#ffffff" stop-opacity="0"/><stop offset="50%" stop-color="#ffffff" stop-opacity=".8"/><stop offset="100%" stop-color="#ffffff" stop-opacity="0"/>
      <animate attributeName="x1" values="-300;1200" dur="4s" repeatCount="indefinite"/><animate attributeName="x2" values="-80;1420" dur="4s" repeatCount="indefinite"/>
    </linearGradient>
    <filter id="dg" x="-300%" y="-300%" width="700%" height="700%"><feGaussianBlur stdDeviation="1.8" result="b"/><feMerge><feMergeNode in="b"/><feMergeNode in="b"/><feMergeNode in="SourceGraphic"/></feMerge></filter>
    <path id="dline" d="M0 5 H1200"/>
  </defs>
  <rect x="0" y="4" width="1200" height="2" rx="1" fill="url(#base)"/>
  <rect x="0" y="4" width="1200" height="2" rx="1" fill="url(#pulse)"/>
  <circle r="2.4" fill="#F6FFE0" filter="url(#dg)"><animateMotion dur="4s" begin="-0.5s" repeatCount="indefinite"><mpath xlink:href="#dline"/></animateMotion></circle>
  <circle r="1.6" fill="{CYAN}" opacity=".7" filter="url(#dg)"><animateMotion dur="4s" begin="-2.5s" repeatCount="indefinite"><mpath xlink:href="#dline"/></animateMotion></circle>
</svg>
''')


# ------------------------------------------------------------------ flow: why (direct Burp vs via impersonate-proxy)
def flow():
    W, H = 1200, 330
    rnd = random.Random(11)
    yA, yB = 92, 232
    def box(x, y, w, t1, t2, col="#ffffff", op=".16"):
        return (f'<rect x="{x}" y="{y-24}" width="{w}" height="48" rx="10" fill="#090B0E" stroke="{col}" stroke-opacity="{op}"/>'
                f'<text x="{x+14}" y="{y-4}" font-family="{SANS}" font-size="13" font-weight="600" fill="{TX}">{t1}</text>'
                f'<text x="{x+14}" y="{y+13}" font-family="{MONO}" font-size="10.5" fill="{MUT}">{t2}</text>')
    def chip(x, y, t, col):
        w = 9 + len(t) * 6.6
        return (f'<rect x="{x - w/2:.1f}" y="{y-11}" width="{w:.1f}" height="22" rx="7" fill="{col}" fill-opacity=".10" stroke="{col}" stroke-opacity=".45"/>'
                f'<text x="{x}" y="{y+4}" text-anchor="middle" font-family="{MONO}" font-size="10.5" fill="{col}">{t}</text>')
    s = f'''<svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" viewBox="0 0 {W} {H}" width="{W}" height="{H}" role="img" aria-label="direct Burp TLS is blocked (403); through impersonate-proxy the Chrome fingerprint passes (200)">
  <defs>
    {DEFS}
    <clipPath id="card"><rect width="{W}" height="{H}" rx="14"/></clipPath>
    <path id="pa" d="M200,{yA} L716,{yA}"/>
    <path id="pb" d="M200,{yB} L1010,{yB}"/>
  </defs>
  <rect width="{W}" height="{H}" rx="14" fill="{BG}"/>
  <g clip-path="url(#card)">
    {nebula(W, H, .7)}
    <g opacity=".55">{mesh(rnd, 0, 150, W, H, 46, 88, op=.8)}</g>
    <rect y="{(yA+yB)/2:.0f}" width="{W}" height="1" fill="#ffffff" fill-opacity=".06"/>
  </g>

  <!-- lane A: Burp direct -->
  <text x="40" y="{yA-46}" font-family="{MONO}" font-size="11" letter-spacing="2.4" fill="{CORAL}" fill-opacity=".85">DIRECT · JAVA TLS</text>
  {box(40, yA, 160, "Burp Suite", "JDK TLS stack")}
  <path d="M200,{yA} L716,{yA}" stroke="{CORAL}" stroke-opacity=".35" stroke-width="1.5" stroke-dasharray="2 9" stroke-linecap="round"><animate attributeName="stroke-dashoffset" values="0;-22" dur="1.2s" repeatCount="indefinite"/></path>
  {chip(450, yA - 26, "JA4 t13d4913h2 · 49 ciphers · no GREASE", CORAL)}
  <rect x="722" y="{yA-34}" width="10" height="68" rx="3" fill="{CORAL}" fill-opacity=".85"/>
  <text x="746" y="{yA-6}" font-family="{SANS}" font-size="13" font-weight="600" fill="{TX}">bot / WAF fingerprint check</text>
  <text x="746" y="{yA+12}" font-family="{MONO}" font-size="10.5" fill="{MUT}">UA says Chrome, TLS says Java</text>
  <g transform="translate(1040,{yA})">
    <circle r="22" fill="{CORAL}" fill-opacity=".12" stroke="{CORAL}" stroke-opacity=".55"/>
    <text y="5" text-anchor="middle" font-family="{MONO}" font-size="14" font-weight="700" fill="{CORAL}">403</text>
  </g>
  {comet("pa", 2.6, 0, CORAL, n=5)}
  <circle cx="716" cy="{yA}" r="6" fill="none" stroke="{CORAL}" stroke-width="1.6" opacity="0">
    <animate attributeName="r" values="4;4;22" keyTimes="0;.98;1" dur="2.6s" repeatCount="indefinite"/>
    <animate attributeName="opacity" values="0;0;.9" keyTimes="0;.98;1" dur="2.6s" repeatCount="indefinite"/>
  </circle>
  <circle cx="716" cy="{yA}" r="4" fill="{CORAL}" opacity="0"><animate attributeName="opacity" values="0;0;1;0" keyTimes="0;.9;.97;1" dur="2.6s" repeatCount="indefinite"/></circle>

  <!-- lane B: through impersonate-proxy -->
  <text x="40" y="{yB-46}" font-family="{MONO}" font-size="11" letter-spacing="2.4" fill="{LIME}" fill-opacity=".9">VIA IMPERSONATE-PROXY</text>
  {box(40, yB, 160, "Burp Suite", "upstream → :8090")}
  <path d="M200,{yB} L1010,{yB}" stroke="{CYAN}" stroke-opacity=".5" stroke-width="2" stroke-dasharray="2 9" stroke-linecap="round"><animate attributeName="stroke-dashoffset" values="0;-22" dur="1.1s" repeatCount="indefinite"/></path>
  {orb(470, yB, label=False)}
  <text x="470" y="{yB+50}" text-anchor="middle" font-family="{MONO}" font-size="11.5" fill="{TX2}">impersonate-proxy</text>
  <text x="470" y="{yB+66}" text-anchor="middle" font-family="{MONO}" font-size="10.5" fill="{MUT}">127.0.0.1:8090 · preset chrome</text>
  {chip(330, yB - 26, "re-handshake", CYAN)}
  {chip(730, yB - 26, "JA4 t13d1516h2 · Chrome H2 SETTINGS", LIME)}
  <rect x="722" y="{yB+20}" width="10" height="0" fill="{LIME}"/>
  <text x="746" y="{yB+42}" font-family="{MONO}" font-size="10.5" fill="{MUT}">UA · TLS · H2 all say Chrome</text>
  <g transform="translate(1040,{yB})">
    <circle r="22" fill="{LIME}" fill-opacity=".12" stroke="{LIME}" stroke-opacity=".6"/>
    <text y="5" text-anchor="middle" font-family="{MONO}" font-size="14" font-weight="700" fill="{LIME}">200</text>
    <circle r="22" fill="none" stroke="{LIME}" opacity="0"><animate attributeName="r" values="22;22;40" keyTimes="0;.96;1" dur="2.6s" begin="-.4s" repeatCount="indefinite"/><animate attributeName="opacity" values="0;0;.7" keyTimes="0;.96;1" dur="2.6s" begin="-.4s" repeatCount="indefinite"/></circle>
  </g>
  {comet("pb", 2.6, -.4, CYAN, n=6)}
  <rect x=".5" y=".5" width="{W-1}" height="{H-1}" rx="14" fill="none" stroke="#ffffff" stroke-opacity=".08"/>
</svg>
'''
    write("flow.svg", s)


# ------------------------------------------------------------------ states: the status pill cycling through what --status can say
def states():
    W, H = 1200, 196
    S = [("RUNNING", "0", LIME, "registered exe owns :8090"), ("STOPPED", "1", GREY, "nothing listening"),
         ("FOREIGN", "2", AMBER, "another process owns the port"), ("HASH", "3", AMBER, "SHA-256 differs from TOFU"),
         ("CONFIG", "4", CORAL, "fp-proxy folder not set")]
    cw, gap, x0, T = 208, 16, 40, 10.0
    cards = []
    for i, (name, code, col, note) in enumerate(S):
        x = x0 + i * (cw + gap)
        a, b = i / len(S), (i + 1) / len(S)
        kt = f"0;{a:.3f};{a + .02:.3f};{b - .02:.3f};{b:.3f};1" if i else f"0;0.001;0.02;{b - .02:.3f};{b:.3f};1"
        on = f'<animate attributeName="opacity" values="0;0;1;1;0;0" keyTimes="{kt}" dur="{T}s" repeatCount="indefinite"/>'
        cards.append(f'''<g transform="translate({x},44)">
    <rect width="{cw}" height="112" rx="13" fill="#12151B" fill-opacity=".78" stroke="#ffffff" stroke-opacity=".07"/>
    <g opacity="0">{on}
      <rect width="{cw}" height="112" rx="13" fill="{col}" fill-opacity=".07" stroke="{col}" stroke-opacity=".55"/>
      <circle cx="{cw - 22}" cy="22" r="10" fill="{col}" opacity="0"><animate attributeName="r" values="4;14" dur="1.6s" repeatCount="indefinite"/><animate attributeName="opacity" values=".6;0" dur="1.6s" repeatCount="indefinite"/></circle>
    </g>
    <circle cx="{cw - 22}" cy="22" r="4" fill="{col}"/>
    <text x="18" y="27" font-family="{MONO}" font-size="10" letter-spacing="1.6" fill="{MUT}">EXIT {code}</text>
    <text x="16" y="66" font-family="{MONO}" font-size="25" font-weight="700" letter-spacing="-.5" fill="{col}">{name}</text>
    <text x="18" y="92" font-family="{MONO}" font-size="10.5" fill="{TX2}">{note}</text>
  </g>''')
    s = f'''<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {W} {H}" width="{W}" height="{H}" role="img" aria-label="--status exit codes: 0 running, 1 stopped, 2 foreign, 3 hash, 4 config">
  <defs>{DEFS}<clipPath id="card"><rect width="{W}" height="{H}" rx="14"/></clipPath></defs>
  <rect width="{W}" height="{H}" rx="14" fill="{BG}"/>
  <g clip-path="url(#card)">{nebula(W, H, .6)}</g>
  <text x="40" y="28" font-family="{MONO}" font-size="11" letter-spacing="2.4" fill="{CYAN}" fill-opacity=".9">FpProxyManager --status [--json]</text>
  {"".join(cards)}
  <text x="40" y="180" font-family="{MONO}" font-size="10.5" fill="{MUT}">state = PID owning 127.0.0.1:8090 → its exe path → SHA-256 (trust on first use) · stop only kills the registered path</text>
  <rect x=".5" y=".5" width="{W-1}" height="{H-1}" rx="14" fill="none" stroke="#ffffff" stroke-opacity=".08"/>
</svg>
'''
    write("states.svg", s)


hero(); divider(); flow(); states()
