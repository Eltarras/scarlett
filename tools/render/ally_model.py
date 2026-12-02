"""Builds a ROG Xbox Ally X model in Blender and renders it for Scarlett's controller settings.

Shapes are traced from the front photo, in photo pixels (1400 x 587, the device is 290 mm wide).
Run: blender -b -P tools/render/ally_model.py -- <out dir> [test|all]
"""
import bpy, bmesh, math, json, os, re, sys
from mathutils import Vector, Matrix

args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
OUT = os.path.abspath(args[0] if args else "render-out")
MODE = args[1] if len(args) > 1 else "test"
os.makedirs(OUT, exist_ok=True)

S = 29.0 / 1400.0          # 1 Blender unit = 1 cm
CX, CY = 700.0, 293.0
T = 1.1                    # half thickness of the front shell (cm)
FRONT = -(T + 0.35)        # world Y of the front face (camera looks along +Y)

def P(px, py):
    return ((px - CX) * S, (CY - py) * S)

# ---------------------------------------------------------------- scene
for o in list(bpy.data.objects):
    bpy.data.objects.remove(o, do_unlink=True)
scene = bpy.context.scene
root = bpy.data.objects.new("Ally", None)
scene.collection.objects.link(root)

def link(o, parent=root):
    if o.name not in scene.collection.objects:
        scene.collection.objects.link(o)
    o.parent = parent
    return o

# ---------------------------------------------------------------- materials
def mat(name, color, rough=0.45, metal=0.0, emit=None, strength=0.0, coat=0.0):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    b = m.node_tree.nodes["Principled BSDF"]
    b.inputs["Base Color"].default_value = (*color, 1)
    b.inputs["Roughness"].default_value = rough
    b.inputs["Metallic"].default_value = metal
    if coat:
        b.inputs["Coat Weight"].default_value = coat
    if emit:
        b.inputs["Emission Color"].default_value = (*emit, 1)
        b.inputs["Emission Strength"].default_value = strength
    return m

def srgb(h):
    h = h.lstrip("#")
    c = [int(h[i:i + 2], 16) / 255 for i in (0, 2, 4)]
    return tuple((x / 12.92) if x <= 0.04045 else ((x + 0.055) / 1.055) ** 2.4 for x in c)

M_BODY = mat("Body", srgb("#202324"), rough=0.5)
# fine dotted texture like the real shell
nt = M_BODY.node_tree
vor = nt.nodes.new("ShaderNodeTexVoronoi"); vor.inputs["Scale"].default_value = 40.0
tc = nt.nodes.new("ShaderNodeTexCoord")
nt.links.new(tc.outputs["Object"], vor.inputs["Vector"])
ramp = nt.nodes.new("ShaderNodeValToRGB")
ramp.color_ramp.elements[0].position = 0.18; ramp.color_ramp.elements[1].position = 0.26
nt.links.new(vor.outputs["Distance"], ramp.inputs["Fac"])
bump = nt.nodes.new("ShaderNodeBump"); bump.inputs["Strength"].default_value = 0.18; bump.inputs["Distance"].default_value = 0.02
nt.links.new(ramp.outputs["Color"], bump.inputs["Height"])
nt.links.new(bump.outputs["Normal"], nt.nodes["Principled BSDF"].inputs["Normal"])

M_GRIP = mat("Grip", srgb("#2a2e2f"), rough=0.7)
M_GLASS = mat("Glass", srgb("#050606"), rough=0.04, coat=1.0)
M_BEZEL = mat("Bezel", srgb("#0c0d0d"), rough=0.3)
M_BTN = mat("Button", srgb("#161819"), rough=0.32)
M_BTN2 = mat("ButtonSoft", srgb("#202325"), rough=0.5)
M_LETTER = mat("Letter", srgb("#c9cecb"), rough=0.4)
M_DARK = mat("Recess", srgb("#0a0b0b"), rough=0.8)
M_STICK = mat("Stick", srgb("#151718"), rough=0.7)
M_RING_L = mat("RingL", srgb("#9b6bff"), emit=srgb("#a064ff"), strength=6)
M_RING_R = mat("RingR", srgb("#5be08a"), emit=srgb("#58e07a"), strength=6)
M_HI = mat("Highlight", srgb("#84e08c"), emit=srgb("#84e08c"), strength=3.5)
M_HOLD = bpy.data.materials.new("Holdout"); M_HOLD.use_nodes = True
hn = M_HOLD.node_tree
hn.nodes.remove(hn.nodes["Principled BSDF"])
hn.links.new(hn.nodes.new("ShaderNodeHoldout").outputs[0], hn.nodes["Material Output"].inputs["Surface"])

# left ring: purple -> blue gradient across the ring
nt = M_RING_L.node_tree
tc = nt.nodes.new("ShaderNodeTexCoord"); sep = nt.nodes.new("ShaderNodeSeparateXYZ")
nt.links.new(tc.outputs["Object"], sep.inputs[0])
mr = nt.nodes.new("ShaderNodeMapRange"); mr.inputs["From Min"].default_value = -1.2; mr.inputs["From Max"].default_value = 1.2
nt.links.new(sep.outputs["X"], mr.inputs["Value"])
cr = nt.nodes.new("ShaderNodeValToRGB")
cr.color_ramp.elements[0].color = (*srgb("#d05cff"), 1); cr.color_ramp.elements[1].color = (*srgb("#33c6f2"), 1)
nt.links.new(mr.outputs["Result"], cr.inputs["Fac"])
nt.links.new(cr.outputs["Color"], nt.nodes["Principled BSDF"].inputs["Emission Color"])

# ---------------------------------------------------------------- helpers
def path_points(d):
    """Parse an absolute M/L/C/Q/Z path into bezier knots [(co, left, right)]."""
    toks = re.findall(r"[MLCQZ]|-?\d+(?:\.\d+)?", d)
    knots, i, cmd, cur = [], 0, None, None
    def num():
        nonlocal i
        v = float(toks[i]); i += 1; return v
    while i < len(toks):
        if toks[i] in "MLCQZ":
            cmd = toks[i]; i += 1
            if cmd == "Z":
                continue
        if cmd == "M":
            cur = Vector(P(num(), num())); knots.append([cur, cur.copy(), cur.copy()]); cmd = "L"
        elif cmd == "L":
            p = Vector(P(num(), num()))
            knots[-1][2] = cur.lerp(p, 1 / 3)
            knots.append([p, cur.lerp(p, 2 / 3), p.copy()]); cur = p
        elif cmd == "C":
            c1 = Vector(P(num(), num())); c2 = Vector(P(num(), num())); p = Vector(P(num(), num()))
            knots[-1][2] = c1
            knots.append([p, c2, p.copy()]); cur = p
        elif cmd == "Q":
            q = Vector(P(num(), num())); p = Vector(P(num(), num()))
            knots[-1][2] = cur.lerp(q, 2 / 3)
            knots.append([p, p.lerp(q, 2 / 3), p.copy()]); cur = p
    if (knots[0][0] - knots[-1][0]).length < 1e-4:   # closing point duplicates the first
        knots[0][1] = knots[-1][1]; knots.pop()
    return knots

def mirror_d(d):
    n = [0]
    def f(m):
        v = m.group(0); r = str(1400 - float(v)) if n[0] % 2 == 0 else v; n[0] += 1; return r
    return re.sub(r"-?\d+(?:\.\d+)?", f, d)

def shape(name, d, depth, bevel, material, y_front, res=32):
    """Extrude a 2D path (photo px) toward the camera; its face sits at world y = y_front."""
    cu = bpy.data.curves.new(name, "CURVE")
    cu.dimensions = "2D"; cu.fill_mode = "BOTH"; cu.resolution_u = res
    cu.extrude = depth / 2; cu.bevel_depth = bevel; cu.bevel_resolution = 8
    sp = cu.splines.new("BEZIER")
    ks = path_points(d)
    sp.bezier_points.add(len(ks) - 1)
    for bp, (co, l, r) in zip(sp.bezier_points, ks):
        bp.co = (co.x, co.y, 0); bp.handle_left = (l.x, l.y, 0); bp.handle_right = (r.x, r.y, 0)
        bp.handle_left_type = bp.handle_right_type = "FREE"
    sp.use_cyclic_u = True
    o = bpy.data.objects.new(name, cu)
    o.rotation_euler = (math.radians(90), 0, 0)
    o.location = (0, y_front + depth / 2 + bevel, 0)
    cu.materials.append(material)
    return link(o)

def cyl(name, px, py, r_px, depth, y_front, material, bevel=0.05, verts=64):
    x, z = P(px, py)
    bpy.ops.mesh.primitive_cylinder_add(vertices=verts, radius=r_px * S, depth=depth,
                                        location=(x, y_front + depth / 2, z), rotation=(math.radians(90), 0, 0))
    o = bpy.context.object; o.name = name
    if bevel:
        m = o.modifiers.new("bev", "BEVEL"); m.width = bevel; m.segments = 4; m.limit_method = "ANGLE"
    bpy.ops.object.shade_smooth()
    o.data.materials.append(material)
    return link(o)

def torus(name, px, py, r_px, minor, y, material):
    x, z = P(px, py)
    bpy.ops.mesh.primitive_torus_add(major_radius=r_px * S, minor_radius=minor, major_segments=96, minor_segments=16,
                                     location=(x, y, z), rotation=(math.radians(90), 0, 0))
    o = bpy.context.object; o.name = name
    bpy.ops.object.shade_smooth(); o.data.materials.append(material)
    return link(o)

def text(name, s, px, py, size, y, material):
    x, z = P(px, py)
    cu = bpy.data.curves.new(name, "FONT"); cu.body = s; cu.size = size; cu.extrude = 0.01
    cu.align_x = "CENTER"; cu.align_y = "CENTER"
    o = bpy.data.objects.new(name, cu)
    o.location = (x, y, z); o.rotation_euler = (math.radians(90), 0, 0)
    cu.materials.append(material)
    return link(o)

def rbox(name, px0, px1, ztop, zh, y0, y1, material, bevel=0.18):
    x0, _ = P(px0, 0); x1, _ = P(px1, 0)
    bpy.ops.mesh.primitive_cube_add(location=((x0 + x1) / 2, (y0 + y1) / 2, ztop - zh / 2))
    o = bpy.context.object; o.name = name
    o.scale = ((x1 - x0) / 2, (y1 - y0) / 2, zh / 2)
    bpy.ops.object.transform_apply(scale=True)
    m = o.modifiers.new("bev", "BEVEL"); m.width = bevel; m.segments = 5
    bpy.ops.object.shade_smooth()
    o.data.materials.append(material)
    return link(o)

# ---------------------------------------------------------------- body
BODY = ("M700,14 L255,14 C240,4 215,2 190,4 L110,12 C70,18 46,40 34,78 C16,140 4,220 4,300 "
        "C4,390 24,470 60,530 C82,566 108,586 150,587 C196,588 226,578 248,566 C262,560 276,565 292,565 "
        "L1108,565 C1124,565 1138,560 1152,566 C1174,578 1204,588 1250,587 C1292,586 1318,566 1340,530 "
        "C1376,470 1396,390 1396,300 C1396,220 1384,140 1366,78 C1354,40 1330,18 1290,12 L1210,4 "
        "C1185,2 1160,4 1145,14 Z")
# ---- body = a thick tablet in the middle + two grips sticking out of it.
# Each grip is the intersection of its front, side and bottom silhouettes (traced from ASUS's photos),
# so it matches the device from all three directions; then everything is fused and the edges rounded.

def sample_path(d, steps=24):
    """Photo-px path -> list of (x, z) cm points."""
    ks = path_points(d); pts = []
    for i in range(len(ks)):
        p0, _, h0 = ks[i]; p1, h1, _ = ks[(i + 1) % len(ks)]
        for k in range(steps):
            t = k / steps
            pts.append(((1 - t) ** 3) * p0 + 3 * ((1 - t) ** 2) * t * h0 + 3 * (1 - t) * t * t * h1 + (t ** 3) * p1)
    return [(v.x, v.y) for v in pts]

def smooth_poly(pts, steps=16, closed=True):
    """Catmull-Rom through corner points -> dense polygon."""
    out = []; n = len(pts)
    for i in range(n if closed else n - 1):
        p0, p1, p2, p3 = (Vector(pts[(i + k) % n]) for k in (-1, 0, 1, 2))
        for k in range(steps):
            u = k / steps
            out.append(0.5 * ((2 * p1) + (-p0 + p2) * u + (2 * p0 - 5 * p1 + 4 * p2 - p3) * u * u + (-p0 + 3 * p1 - 3 * p2 + p3) * u ** 3))
    return [(v.x, v.y) for v in out]

def prism(name, poly, axis, lo, hi):
    """Extrude a 2D polygon along an axis. axis 'y': poly is (x,z); 'x': (y,z); 'z': (x,y)."""
    bm = bmesh.new()
    def co(a, b, c):
        return {"y": (a, c, b), "x": (c, a, b), "z": (a, b, c)}[axis]
    bot = [bm.verts.new(co(u, v, lo)) for u, v in poly]
    top = [bm.verts.new(co(u, v, hi)) for u, v in poly]
    bm.faces.new(bot); bm.faces.new(list(reversed(top)))
    n = len(poly)
    for i in range(n):
        bm.faces.new((bot[i], bot[(i + 1) % n], top[(i + 1) % n], top[i]))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new(name); bm.to_mesh(me); bm.free()
    o = bpy.data.objects.new(name, me); scene.collection.objects.link(o)
    return o

def boolean(target, cutter, op):
    m = target.modifiers.new("b", "BOOLEAN"); m.operation = op; m.object = cutter; m.solver = "EXACT"
    bpy.context.view_layer.objects.active = target
    bpy.ops.object.modifier_apply(modifier=m.name)
    bpy.data.objects.remove(cutter, do_unlink=True)

# front silhouette of the left grip (photo px), closed along the tablet
GRIP_FRONT = ("M330,8 L255,14 C240,4 215,2 190,4 L110,12 C70,18 46,40 34,78 C16,140 4,220 4,300 "
              "C4,390 24,470 60,530 C82,566 108,586 150,587 C196,588 226,578 248,566 C268,554 300,520 330,500 Z")
# side silhouette (y = depth from the front face, z), from the side photo; same for both grips
GRIP_SIDE = [(-1.45, 5.95), (0.6, 6.0), (2.3, 5.6), (2.95, 4.6), (3.25, 2.6), (3.2, 0.1), (2.85, -2.4),
             (2.15, -4.3), (1.4, -5.95), (0.45, -6.05), (-0.45, -4.9), (-1.45, -4.3)]
# bottom silhouette (x, y) of the left grip, from the bottom photo
GRIP_TOP = [(-14.55, -1.45), (-14.5, 0.1), (-14.05, 1.6), (-13.25, 2.7), (-12.3, 3.25), (-11.2, 3.0),
            (-10.4, 2.2), (-10.0, 1.1), (-7.0, 0.6), (-7.0, -1.45)]

side = prism("Side", smooth_poly(GRIP_SIDE), "x", -16, 16)
parts = []
for sgn in (1, -1):
    fp = [(x * sgn, z) for x, z in sample_path(GRIP_FRONT)]
    tp = [(x * sgn, y) for x, y in smooth_poly(GRIP_TOP)]
    if sgn == -1: fp.reverse(); tp.reverse()
    g = prism("Grip", fp, "y", -1.45, 4.0)
    boolean(g, prism("Top", tp, "z", -8, 8), "INTERSECT")
    s2 = side.copy(); s2.data = side.data.copy(); scene.collection.objects.link(s2)
    boolean(g, s2, "INTERSECT")
    parts.append(g)
bpy.data.objects.remove(side, do_unlink=True)

# the tablet: rounded slab holding the screen, slightly wider than the bezel
tab = prism("Tablet", [(-9.6, 6.0), (9.6, 6.0), (9.6, -5.65), (-9.6, -5.65)], "y", -1.45, 0.45)
m = tab.modifiers.new("bev", "BEVEL"); m.width = 0.6; m.segments = 12; m.limit_method = "NONE"
parts.append(tab)

def to_mesh(o):
    dg = bpy.context.evaluated_depsgraph_get()
    me = bpy.data.meshes.new_from_object(o.evaluated_get(dg), depsgraph=dg)
    me.transform(o.matrix_world)
    return me
bm = bmesh.new()
for o in parts:
    bm.from_mesh(to_mesh(o))
for o in parts:
    bpy.data.objects.remove(o, do_unlink=True)
shell_me = bpy.data.meshes.new("Shell"); bm.to_mesh(shell_me); bm.free()
shell = link(bpy.data.objects.new("Shell", shell_me))
bpy.context.view_layer.objects.active = shell; shell.select_set(True)
rm = shell.modifiers.new("remesh", "REMESH"); rm.mode = "VOXEL"; rm.voxel_size = 0.03; rm.adaptivity = 0.0
bpy.ops.object.modifier_apply(modifier="remesh")
sm = shell.modifiers.new("smooth", "SMOOTH"); sm.factor = 0.9; sm.iterations = 40
cs = shell.modifiers.new("relax", "CORRECTIVE_SMOOTH"); cs.iterations = 10; cs.smooth_type = "LENGTH_WEIGHTED"
bpy.ops.object.shade_smooth()
shell.data.materials.append(M_BODY)
body = shell

# screen
shape("Bezel", "M304,15 L1096,15 Q1110,15 1110,29 L1110,551 Q1110,565 1096,565 L304,565 Q290,565 290,551 L290,29 Q290,15 304,15 Z",
      0.06, 0.02, M_BEZEL, FRONT - 0.03)
shape("Screen", "M316,65 L1084,65 Q1088,65 1088,69 L1088,501 Q1088,505 1084,505 L316,505 Q312,505 312,501 L312,69 Q312,65 316,65 Z",
      0.02, 0.0, M_GLASS, FRONT - 0.06)

# top-edge buttons
for x0, x1 in ((492, 544), (560, 604)):
    rbox("TopBtn", x0, x1, P(0, 4)[1] + 0.15, 0.4, -0.6, 0.4, M_BTN2, bevel=0.1)

# speaker grilles: slanted slots
for side in (0, 1):
    for r in range(13):
        for c in range(5):
            px = 214 + c * 11 + (1134 - 208 if side else 0)
            py = 368 + r * 10
            x, z = P(px, py)
            bpy.ops.mesh.primitive_cube_add(size=1, location=(x, FRONT - 0.005, z), rotation=(0, math.radians(-32), 0))
            sl = bpy.context.object; sl.scale = (0.16, 0.02, 0.045); sl.data.materials.append(M_DARK); link(sl)

# ---------------------------------------------------------------- controls
F = FRONT
buttons = {}   # id -> list of objects that light up

def reg(bid, *objs):
    buttons.setdefault(bid, []).extend(objs)

# sticks: dark well, light ring, domed base, concave cap
for bid, (px, py), ring in (("LS", (113, 163), M_RING_L), ("RS", (1186, 245), M_RING_R)):
    cyl(f"{bid}Well", px, py, 52, 0.05, F - 0.04, M_DARK, bevel=0)
    torus(f"{bid}Ring", px, py, 54, 0.11, F - 0.05, ring)
    x, z = P(px, py)
    bpy.ops.mesh.primitive_uv_sphere_add(segments=48, ring_count=24, radius=40 * S, location=(x, F, z))
    dome = bpy.context.object; dome.scale = (1, 0.32, 1); bpy.ops.object.shade_smooth()
    dome.data.materials.append(M_STICK); link(dome)
    cap = cyl(f"{bid}Cap", px, py, 37, 0.45, F - 1.0, M_STICK, bevel=0.12)
    rim = torus(f"{bid}Rim", px, py, 31, 0.07, F - 1.02, M_BTN2)
    reg(bid, cap, rim, dome)

# d-pad
cyl("DpadBase", 222, 258, 58, 0.08, F - 0.07, M_BTN2, bevel=0.03)
ARMS = {
    "DU": "M205,241 L205,220 Q205,212 213,212 L231,212 Q239,212 239,220 L239,241 L222,258 Z",
    "DD": "M205,275 L222,258 L239,275 L239,296 Q239,304 231,304 L213,304 Q205,304 205,296 Z",
    "DL": "M205,241 L222,258 L205,275 L184,275 Q176,275 176,267 L176,249 Q176,241 184,241 Z",
    "DR": "M239,241 L260,241 Q268,241 268,249 L268,267 Q268,275 260,275 L239,275 L222,258 Z",
}
for bid, d in ARMS.items():
    reg(bid, shape(bid, d, 0.32, 0.05, M_BTN, F - 0.4))

# face buttons
for bid, (px, py) in {"A": (1270, 178), "B": (1318, 130), "X": (1222, 130), "Y": (1270, 82)}.items():
    b = cyl(bid, px, py, 24, 0.4, F - 0.42, M_BTN, bevel=0.1)
    t = text(f"{bid}Txt", bid, px, py, 0.62, F - 0.435, M_LETTER)
    reg(bid, b)

# Xbox, Library, View, Command Center, Menu (not mappable)
shape("XboxBtn", "M213,96 L235,108 L235,132 L213,144 L191,132 L191,108 Z", 0.3, 0.06, M_BTN, F - 0.32)
torus("XboxGlyph", 213, 120, 11, 0.025, F - 0.34, M_LETTER)
for px, py in ((268, 93), (268, 145), (1132, 95), (1132, 145)):
    shape("SmallBtn", f"M{px-15},{py-12} Q{px-15},{py-20} {px-7},{py-20} L{px+7},{py-20} Q{px+15},{py-20} {px+15},{py-12} "
          f"L{px+15},{py+12} Q{px+15},{py+20} {px+7},{py+20} L{px-7},{py+20} Q{px-15},{py+20} {px-15},{py+12} Z",
          0.25, 0.05, M_BTN, F - 0.27)

# shoulder buttons: swept along the shoulder (bumpers) and down the back of the grip (triggers)
def catmull(pts, t):
    n = len(pts) - 1; i = min(int(t * n), n - 1); u = t * n - i
    p0, p1, p2, p3 = pts[max(i - 1, 0)], pts[i], pts[i + 1], pts[min(i + 2, n)]
    return [0.5 * ((2 * b) + (-a + c) * u + (2 * a - 5 * b + 4 * c - d) * u * u + (-a + 3 * b - 3 * c + d) * u ** 3)
            for a, b, c, d in zip(p0, p1, p2, p3)]

def sweep(name, pts, ref, material, rings=40, seg=32):
    bm = bmesh.new()
    for k in range(rings + 1):
        t = k / rings
        x, y, z, r1, r2 = catmull(pts, t)
        a0 = Vector(catmull(pts, max(t - 0.01, 0))[:3]); a1 = Vector(catmull(pts, min(t + 0.01, 1))[:3])
        tan = (a1 - a0).normalized()
        u = (Vector(ref) - tan * tan.dot(Vector(ref))).normalized(); v = tan.cross(u)
        for j in range(seg):
            q = 2 * math.pi * j / seg
            bm.verts.new(Vector((x, y, z)) + u * (r1 * math.cos(q)) + v * (r2 * math.sin(q)))
    bmesh.ops.convex_hull(bm, input=bm.verts)
    me = bpy.data.meshes.new(name); bm.to_mesh(me); bm.free()
    o = bpy.data.objects.new(name, me)
    o.modifiers.new("sub", "SUBSURF").levels = 2
    o.data.materials.append(material)
    for poly in me.polygons: poly.use_smooth = True
    return link(o)

BUMPER = [(-13.5, -0.75, 5.55, 0.3, 0.72), (-12.4, -0.85, 6.05, 0.32, 0.78), (-10.8, -0.85, 6.25, 0.32, 0.78), (-9.3, -0.8, 6.28, 0.3, 0.72)]
TRIGGER = [(-11.4, 0.55, 6.45, 1.75, 0.45), (-11.5, 1.6, 6.25, 1.9, 0.5), (-11.6, 2.5, 5.5, 1.9, 0.5), (-11.6, 3.0, 4.4, 1.7, 0.45)]
for side, sgn in (("L", 1), ("R", -1)):
    mirror = lambda pts: [(x * sgn, y, z, r1, r2) for x, y, z, r1, r2 in pts]
    reg(side + "B", sweep(side + "B", mirror(BUMPER), (0, 0, 1), M_BTN))
    reg(side + "T", sweep(side + "T", mirror(TRIGGER), (1, 0, 0), M_BTN))

# soft reflection on the screen glass (seen only in reflections)
bpy.ops.mesh.primitive_plane_add(size=1, location=(-8, -70, 30))
ref = bpy.context.object; ref.name = "Reflector"; ref.scale = (60, 18, 1)
ref.rotation_euler = (math.radians(70), 0, math.radians(-8))
mref = mat("Reflector", (1, 1, 1), emit=(1, 1, 1), strength=1.6); ref.data.materials.append(mref)
ref.visible_camera = False; ref.visible_diffuse = False; ref.visible_shadow = False; ref.visible_volume_scatter = False

# ---------------------------------------------------------------- light, camera, render
world = scene.world or bpy.data.worlds.new("World"); scene.world = world
world.use_nodes = True
world.node_tree.nodes["Background"].inputs["Color"].default_value = (0.02, 0.022, 0.021, 1)
world.node_tree.nodes["Background"].inputs["Strength"].default_value = 0.6

def area(name, loc, size, energy, color=(1, 1, 1)):
    l = bpy.data.lights.new(name, "AREA"); l.size = size; l.energy = energy; l.color = color
    o = bpy.data.objects.new(name, l); o.location = loc
    scene.collection.objects.link(o)
    d = Vector((0, 0, 0)) - Vector(loc)
    o.rotation_euler = d.to_track_quat("-Z", "Y").to_euler()
    return o

area("Key", (-22, -40, 30), 30, 16000)
area("Fill", (30, -35, -5), 25, 2500, (0.85, 0.9, 1.0))
area("Rim", (0, 30, 25), 25, 9000)
area("RimL", (-40, 10, 10), 15, 5000)
area("RimR", (40, 10, 10), 15, 5000)
area("Top", (0, -6, 40), 20, 2500)

cam_d = bpy.data.cameras.new("Cam"); cam_d.lens = 85
cam = bpy.data.objects.new("Cam", cam_d); scene.collection.objects.link(cam)
cam.location = (0, -120, 0); cam.rotation_euler = (math.radians(90), 0, 0)
scene.camera = cam
cam_d.sensor_fit = "HORIZONTAL"
# frame the device (32 cm wide incl. margin) at 16:9
cam_d.lens = 85
dist = 32.0 * cam_d.lens / cam_d.sensor_width
cam.location = (0, -dist, 0.3)

scene.render.engine = "CYCLES"
scene.cycles.device = "GPU"
prefs = bpy.context.preferences.addons["cycles"].preferences
try:
    prefs.compute_device_type = "METAL"; prefs.get_devices()
    for dev in prefs.devices: dev.use = True
except Exception:
    scene.cycles.device = "CPU"
scene.cycles.samples = 48 if MODE == "test" else 64
scene.cycles.use_denoising = True
scene.render.resolution_x, scene.render.resolution_y = 1280, 720
scene.render.film_transparent = True
scene.render.image_settings.file_format = "PNG"
scene.render.image_settings.color_mode = "RGBA"
scene.view_settings.view_transform = "AgX"
scene.view_settings.look = "AgX - Medium High Contrast"
scene.view_settings.exposure = 0.5

def pose(turn, tilt):
    """turn: yaw in degrees (device turns to show its right side); tilt: top toward camera."""
    root.rotation_euler = (math.radians(tilt), 0, math.radians(turn))
    root.location = (0, 0, -tilt * 0.05)

def render(path):
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)

def project(obj_or_point):
    from bpy_extras.object_utils import world_to_camera_view
    co = obj_or_point if isinstance(obj_or_point, Vector) else obj_or_point.matrix_world.translation
    v = world_to_camera_view(scene, cam, co)
    return [round(v.x, 4), round(1 - v.y, 4)]

def masks(view):
    """One PNG per visible button: the button glowing, everything else cut out."""
    originals = {o: list(o.data.materials) for o in scene.objects if o.type in ("MESH", "CURVE", "FONT")}
    lit = {o for objs in buttons.values() for o in objs}
    for bid, objs in buttons.items():
        for o in originals:
            for i in range(len(o.data.materials)):
                o.data.materials[i] = M_HI if o in objs else M_HOLD
        render(os.path.join(OUT, f"{view}_{bid}.png"))
    for o, ms in originals.items():
        for i, m in enumerate(ms):
            o.data.materials[i] = m

def ease(t):
    return t * t * (3 - 2 * t)

bpy.context.view_layer.update()
if MODE == "test":
    pose(-28, 14); render(os.path.join(OUT, "test_turn.png"))
    pose(0, 0); render(os.path.join(OUT, "test_front.png"))
    pose(0, 62); render(os.path.join(OUT, "test_top.png"))
    pose(0, 30); render(os.path.join(OUT, "test_mid.png"))
    pose(-80, 5); render(os.path.join(OUT, "test_side.png"))
    pose(-145, 12); render(os.path.join(OUT, "test_back.png"))
else:
    n = 36   # intro: turn in from three-quarters to straight on
    for f in range(n):
        t = ease(f / (n - 1)); pose(-34 * (1 - t), 16 * (1 - t))
        render(os.path.join(OUT, f"intro_{f:02d}.png"))
    n = 18   # tilt: front -> top edge (bumpers and triggers)
    for f in range(n):
        t = ease(f / (n - 1)); pose(0, 62 * t)
        render(os.path.join(OUT, f"tilt_{f:02d}.png"))
    pose(0, 0); bpy.context.view_layer.update(); masks("front")
    pose(0, 62); bpy.context.view_layer.update(); masks("top")
    pose(0, 0); bpy.context.view_layer.update()
    screen = bpy.data.objects["Screen"]
    corners = [screen.matrix_world @ Vector(c) for c in screen.bound_box]
    pts = [project(c) for c in corners]
    xs = [p[0] for p in pts]; ys = [p[1] for p in pts]
    json.dump({"screen": [min(xs), min(ys), max(xs), max(ys)]}, open(os.path.join(OUT, "layout.json"), "w"), indent=1)
print("done", OUT)
