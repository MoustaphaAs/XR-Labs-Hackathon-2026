"""Extract embedded images (Video.Content) from a binary FBX and map materials to their textures.

Usage: python -I fbx_extract_media.py <file.fbx> <out_dir>
Writes <out_dir>/<image files> and <out_dir>/material_textures.json:
  {"materials": {"<material name>": {"diffuse": "file.png", "normal": "file.png", "color": [r,g,b]}}, "images": N}
Reads the source FBX only; never modifies it.
"""
import json, os, struct, sys, zlib


def read_props(d, o, n):
    props = []
    for _ in range(n):
        t = chr(d[o]); o += 1
        if t == 'Y': props.append(struct.unpack_from('<h', d, o)[0]); o += 2
        elif t == 'C': props.append(d[o] != 0); o += 1
        elif t == 'I': props.append(struct.unpack_from('<i', d, o)[0]); o += 4
        elif t == 'F': props.append(struct.unpack_from('<f', d, o)[0]); o += 4
        elif t == 'D': props.append(struct.unpack_from('<d', d, o)[0]); o += 8
        elif t == 'L': props.append(struct.unpack_from('<q', d, o)[0]); o += 8
        elif t in 'fdlib':
            cnt, enc, clen = struct.unpack_from('<III', d, o); o += 12
            raw = d[o:o + clen]; o += clen
            props.append(('array', t, cnt, enc, len(raw)))  # arrays are not needed here
        elif t in 'SR':
            ln = struct.unpack_from('<I', d, o)[0]; o += 4
            raw = d[o:o + ln]; o += ln
            props.append(raw if t == 'R' else raw.decode('utf-8', 'replace'))
        else:
            raise ValueError(f'unknown property type {t!r} at {o}')
    return props, o


def parse(d):
    ver = struct.unpack_from('<I', d, 23)[0]
    wide = ver >= 7500
    hdr = 25 if wide else 13

    def node(o):
        if wide: end, nprop, plen = struct.unpack_from('<QQQ', d, o); o += 24
        else: end, nprop, plen = struct.unpack_from('<III', d, o); o += 12
        nlen = d[o]; o += 1
        if end == 0: return None, o
        name = d[o:o + nlen].decode('ascii', 'replace'); o += nlen
        props, o2 = read_props(d, o, nprop)
        o = o2
        kids = []
        while o < end - hdr:
            k, o = node(o)
            if k is None: break
            kids.append(k)
        return {'name': name, 'props': props, 'kids': kids}, end

    o = 27; top = []
    while o < len(d) - hdr:
        n, o = node(o)
        if n is None: break
        top.append(n)
    return ver, top


def child(n, name):
    for k in n['kids']:
        if k['name'] == name: return k
    return None


def main(src, out):
    d = open(src, 'rb').read()
    ver, top = parse(d)
    objs = child({'kids': top}, 'Objects'); conns = child({'kids': top}, 'Connections')
    videos, textures, materials = {}, {}, {}
    for n in objs['kids']:
        uid = n['props'][0]; nm = n['props'][1].split('\x00')[0] if len(n['props']) > 1 else ''
        if n['name'] == 'Video':
            fn = child(n, 'RelativeFilename') or child(n, 'Filename')
            content = child(n, 'Content')
            blob = content['props'][0] if content and content['props'] and isinstance(content['props'][0], (bytes, bytearray)) else b''
            videos[uid] = {'name': nm, 'file': fn['props'][0] if fn else nm, 'blob': blob}
        elif n['name'] == 'Texture':
            textures[uid] = {'name': nm}
        elif n['name'] == 'Material':
            col = None
            p70 = child(n, 'Properties70')
            if p70:
                for p in p70['kids']:
                    if p['props'] and p['props'][0] in ('DiffuseColor', 'Diffuse') and len(p['props']) >= 7:
                        col = [round(float(x), 4) for x in p['props'][4:7]]
            materials[uid] = {'name': nm, 'color': col}
    tex_video, mat_tex = {}, {}
    for c in conns['kids']:
        p = c['props']
        if p[0] == 'OO' and p[1] in videos and p[2] in textures: tex_video[p[2]] = p[1]
        if p[0] == 'OP' and p[1] in textures and p[2] in materials: mat_tex.setdefault(p[2], []).append((p[3], p[1]))
    os.makedirs(out, exist_ok=True)
    written, used = {}, set()
    for vid, v in videos.items():
        if not v['blob']: continue
        base = os.path.basename(v['file'].replace('\\', '/')) or f'video_{vid}.png'
        stem, ext = os.path.splitext(base)
        name = base; k = 1
        while name.lower() in used and written.get(name.lower()) != len(v['blob']):
            name = f'{stem}_{k}{ext}'; k += 1
        if name.lower() not in used:
            with open(os.path.join(out, name), 'wb') as f: f.write(v['blob'])
            used.add(name.lower()); written[name.lower()] = len(v['blob'])
        v['out'] = name
    result = {}
    for mid, m in materials.items():
        e = {'color': m['color']}
        for prop, tid in mat_tex.get(mid, []):
            vid = tex_video.get(tid)
            if vid is None or 'out' not in videos[vid]: continue
            slot = 'normal' if 'Normal' in prop or 'Bump' in prop else 'diffuse' if 'Diffuse' in prop or 'Color' in prop else prop
            e[slot] = videos[vid]['out']
        result[m['name']] = e
    with open(os.path.join(out, 'material_textures.tsv'), 'w', encoding='utf-8') as f:
        f.write('material\tdiffuse\talpha\tr\tg\tb\n')
        for name, e in result.items():
            c = e.get('color') or [0.6, 0.6, 0.6]
            f.write(f"{name}\t{e.get('diffuse', '')}\t{e.get('TransparencyFactor', e.get('TransparentColor', ''))}\t{c[0]}\t{c[1]}\t{c[2]}\n")
    json.dump({'fbx_version': ver, 'images': len(used), 'videos': len(videos), 'materials': result},
              open(os.path.join(out, 'material_textures.json'), 'w'), indent=1)
    print(f'fbx {ver}: videos={len(videos)} images_written={len(used)} textures={len(textures)} materials={len(materials)} '
          f'with_diffuse={sum(1 for e in result.values() if "diffuse" in e)}')


if __name__ == '__main__':
    main(sys.argv[1], sys.argv[2])
