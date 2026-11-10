# Rapid-fire energy turret for TowerStrategy, built procedurally in Blender.
#
# Run (Blender 5.2):
#   blender --background --factory-startup --python build_energy_turret.py -- \
#       --assets <export folder: fbx, glb, textures> [--renders <dir>] [--tex 2048] [--samples 64]
#
# Output hierarchy (pivots are placed for in-game animation, all rest rotations are identity):
#   Base            static pedestal
#   Yaw             turns around the vertical axis           -> Yaw_Mesh
#     Pitch         raises / lowers the gun head (local X)   -> Pitch_Mesh
#       Barrel      recoils back along local forward         -> Barrel_Mesh
#         Muzzle    shot spawn point, forward = shot direction
#
# Blender frame: X right, -Y forward, Z up. Unity gets +Z forward, +Y up.
# Materials are baked into one texture set (base colour with AO, metallic/smoothness, emission).

import bpy, bmesh, math, os, sys, time
import numpy as np
from mathutils import Vector, Matrix

T_START = time.time()
ARGV = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []


def opt(name, default=None):
    return ARGV[ARGV.index(name) + 1] if name in ARGV else default


HERE = os.path.dirname(os.path.abspath(__file__))
ASSETS = opt("--assets")
RENDERS = opt("--renders")
BLEND = opt("--blend", os.path.join(HERE, "EnergyTurret.blend"))
TEX = int(opt("--tex", "2048"))
SAMPLES = int(opt("--samples", "64"))
NAME = "EnergyTurret"


def log(*a):
    print(f"[turret {time.time() - T_START:6.1f}s]", *a, flush=True)


bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.unit_settings.system = 'METRIC'
scene.unit_settings.scale_length = 1.0

# ---------------------------------------------------------------- palette


def lin(h):
    c = [int(h[i:i + 2], 16) / 255.0 for i in (1, 3, 5)]
    return tuple(x / 12.92 if x <= 0.04045 else ((x + 0.055) / 1.055) ** 2.4 for x in c)


# colour (sRGB hex), metallic, smoothness, AO strength, edge lightening; glow = emission colour
PAL = {
    'Orange': dict(color='#E8812A', metal=0.0, smooth=0.48, ao=0.70, edge=0.14),
    'Beige':  dict(color='#DABD94', metal=0.0, smooth=0.42, ao=0.70, edge=0.10),
    'Dark':   dict(color='#4B4952', metal=0.45, smooth=0.50, ao=0.75, edge=0.22),
    'Darker': dict(color='#302F36', metal=0.50, smooth=0.44, ao=0.70, edge=0.18),
    'Glow':   dict(color='#5EB6FF', glow='#1F8CFF', metal=0.0, smooth=0.85),
    'Lens':   dict(color='#BFE9FF', glow='#5CB8FF', metal=0.0, smooth=0.90),
}
MAT = {}
for _name in PAL:
    MAT[_name] = bpy.data.materials.new(_name)

# ---------------------------------------------------------------- frame helpers

YAW_Z = 0.70                        # top of the static pedestal
TRUN = (0.0, -0.25, 1.95)           # pitch axis (x, forward, z)
BAR = (0.0, TRUN[1] + 0.40, TRUN[2] + 0.10)   # barrel pivot, inside the head
MUZZLE_FB = 1.84


def P(x, f, z):                      # turret frame (x, forward, z) -> Blender
    return Vector((x, -f, z))


def PT(x, fr, zr):                   # relative to the pitch axis
    return P(x, TRUN[1] + fr, TRUN[2] + zr)


def PB(x, fb, zb):                   # relative to the barrel pivot
    return P(x, BAR[1] + fb, BAR[2] + zb)


def RX(d): return Matrix.Rotation(math.radians(d), 4, 'X')
def RY(d): return Matrix.Rotation(math.radians(d), 4, 'Y')
def RZ(d): return Matrix.Rotation(math.radians(d), 4, 'Z')


ALONG_F = RX(90)                     # local +Z -> forward (-Y)


def M(loc, rot=None):
    return Matrix.Translation(loc) @ (rot if rot is not None else Matrix.Identity(4))


def Z(z):
    return Vector((0, 0, z))


def af(d, n=8):                      # across-flats -> circumradius
    return d * 0.5 / math.cos(math.pi / n)

# ---------------------------------------------------------------- bmesh builders


def bm_box(sx, sy, sz):
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    bmesh.ops.scale(bm, vec=(sx, sy, sz), verts=bm.verts)
    return bm


def _ring(n, start):
    start = math.pi / n if start is None else start
    return [start + 2 * math.pi * i / n for i in range(n)]


def bm_prism(n, r, z0, z1, start=None, r1=None, caps='both'):
    """caps: 'both' | 'top' | 'bottom' | 'none' - hidden caps are left out to save texture space."""
    r1 = r if r1 is None else r1
    bm = bmesh.new()
    ang = _ring(n, start)
    b = [bm.verts.new((r * math.cos(a), r * math.sin(a), z0)) for a in ang]
    t = [bm.verts.new((r1 * math.cos(a), r1 * math.sin(a), z1)) for a in ang]
    if caps in ('both', 'bottom'):
        bm.faces.new(b[::-1])
    if caps in ('both', 'top'):
        bm.faces.new(t)
    for i in range(n):
        j = (i + 1) % n
        bm.faces.new((b[i], b[j], t[j], t[i]))
    return bm


def bm_tube(n, ro, ri, z0, z1, start=None):
    bm = bmesh.new()
    ang = _ring(n, start)
    ob = [bm.verts.new((ro * math.cos(a), ro * math.sin(a), z0)) for a in ang]
    ot = [bm.verts.new((ro * math.cos(a), ro * math.sin(a), z1)) for a in ang]
    ib = [bm.verts.new((ri * math.cos(a), ri * math.sin(a), z0)) for a in ang]
    it = [bm.verts.new((ri * math.cos(a), ri * math.sin(a), z1)) for a in ang]
    for i in range(n):
        j = (i + 1) % n
        bm.faces.new((ob[i], ob[j], ot[j], ot[i]))
        bm.faces.new((ib[j], ib[i], it[i], it[j]))
        bm.faces.new((ot[i], ot[j], it[j], it[i]))
        bm.faces.new((ob[j], ob[i], ib[i], ib[j]))
    return bm


def bm_extrude(pts, w0, w1, mapper):
    """Closed 2D profile (u, v) extruded along w; mapper(u, v, w) -> Blender Vector."""
    bm = bmesh.new()
    a = [bm.verts.new(mapper(u, v, w0)) for (u, v) in pts]
    b = [bm.verts.new(mapper(u, v, w1)) for (u, v) in pts]
    bm.faces.new(a)
    bm.faces.new(b[::-1])
    n = len(pts)
    for i in range(n):
        j = (i + 1) % n
        bm.faces.new((a[j], a[i], b[i], b[j]))
    return bm


def bm_recessed(sx, sy, sz, inset, depth):
    """Box whose +Y face carries an inset recess (light frames, vents)."""
    bm = bm_box(sx, sy, sz)
    face = max(bm.faces, key=lambda f: f.calc_center_median().y)
    bmesh.ops.inset_region(bm, faces=[face], thickness=inset, depth=0.0, use_even_offset=True)
    bmesh.ops.translate(bm, vec=(0, -depth, 0), verts=face.verts)
    return bm

# ---------------------------------------------------------------- objects

GROUPS = {'Base': [], 'Yaw': [], 'Pitch': [], 'Barrel': []}
_count = [0]


def add(group, bm, mat, matrix=None, bevel=0.02, segs=2, angle=35):
    if matrix is not None:
        bmesh.ops.transform(bm, matrix=matrix, verts=bm.verts)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    _count[0] += 1
    name = f"{group}_{mat}_{_count[0]:03d}"
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    me.shade_smooth()
    me.materials.append(MAT[mat])
    ob = bpy.data.objects.new(name, me)
    scene.collection.objects.link(ob)
    if bevel > 0:
        m = ob.modifiers.new("Bevel", 'BEVEL')
        m.width = bevel
        m.segments = segs
        m.limit_method = 'ANGLE'
        m.angle_limit = math.radians(angle)
        m.use_clamp_overlap = True
        m.profile = 0.5
    w = ob.modifiers.new("WeightedNormal", 'WEIGHTED_NORMAL')
    w.mode = 'FACE_AREA'
    w.weight = 50
    w.keep_sharp = True
    t = ob.modifiers.new("Triangulate", 'TRIANGULATE')
    t.quad_method = 'BEAUTY'
    t.ngon_method = 'BEAUTY'
    if hasattr(t, "keep_custom_normals"):
        t.keep_custom_normals = True
    GROUPS[group].append(ob)
    return ob


def bolt(group, pos, normal, r=0.028, h=0.026, mat='Darker'):
    n = Vector(normal).normalized()
    q = n.to_track_quat('Z', 'Y' if abs(n.y) < 0.9 else 'X')
    add(group, bm_prism(10, r, -h * 0.5, h * 0.5, start=0), mat, M(pos, q.to_matrix().to_4x4()),
        bevel=0.007, segs=2, angle=40)


def radial(a):
    return Vector((math.cos(a), math.sin(a), 0.0))

# ---------------------------------------------------------------- Base (static pedestal)


def build_base():
    g = 'Base'
    add(g, bm_prism(8, 1.20, 0.0, 0.12, start=0, caps='top'), 'Dark', bevel=0.035, segs=3)
    add(g, bm_tube(16, 1.10, 0.92, 0.10, 0.26), 'Darker', bevel=0.02, segs=2)       # lower band with lights
    add(g, bm_prism(16, 1.00, 0.24, 0.585, caps='none'), 'Dark', bevel=0.0)
    band_apo = 1.10 * math.cos(math.pi / 16)
    for k in range(8):                       # light slots low between the armour pads
        a = math.radians(22.5 + 45 * k)
        rot = RZ(math.degrees(a) - 90)
        add(g, bm_recessed(0.19, 0.05, 0.11, 0.028, 0.02), 'Darker', M(radial(a) * band_apo + Z(0.18), rot), bevel=0.01, segs=2)
        add(g, bm_box(0.135, 0.02, 0.05), 'Glow', M(radial(a) * (band_apo + 0.008) + Z(0.18), rot), bevel=0.005, segs=1)
    for k in range(8):                       # armour pads on the corners
        a = math.radians(45 * k)
        cardinal = k % 2 == 0
        w = 0.70 if cardinal else 0.60

        def mp(u, v, t, a=a):
            return Vector((u * math.cos(a) - t * math.sin(a), u * math.sin(a) + t * math.cos(a), v))
        low = [(0.86, 0.12), (1.16, 0.12), (1.16, 0.39), (0.86, 0.39)]
        up = [(0.86, 0.40), (1.16, 0.40), (1.16, 0.46), (1.04, 0.60), (0.86, 0.60)]
        add(g, bm_extrude(low, -w / 2, w / 2, mp), 'Orange' if cardinal else 'Beige', bevel=0.03, segs=3)
        add(g, bm_extrude(up, -w / 2 + 0.012, w / 2 - 0.012, mp), 'Beige' if cardinal else 'Orange', bevel=0.025, segs=3)
        out, tan = radial(a), Vector((-math.sin(a), math.cos(a), 0))
        for s in (-1, 1):
            bolt(g, out * 1.16 + tan * (s * (w / 2 - 0.085)) + Z(0.33), out)
        if cardinal:
            add(g, bm_box(0.26, 0.03, 0.07), 'Darker', M(out * 1.158 + Z(0.19), RZ(math.degrees(a) - 90)), bevel=0.01, segs=2)
    add(g, bm_prism(16, 1.02, 0.58, 0.645, caps='top'), 'Dark', bevel=0.022, segs=2)    # round deck: no chevrons over the pads
    add(g, bm_prism(48, 0.86, 0.635, YAW_Z, caps='top'), 'Dark', bevel=0.018, segs=2)
    for k in range(8):
        a = math.radians(22.5 + 45 * k)
        add(g, bm_box(0.13, 0.02, 0.028), 'Glow', M(radial(a) * 0.858 + Z(0.668), RZ(math.degrees(a) - 90)), bevel=0.005, segs=1)

# ---------------------------------------------------------------- Yaw (turntable + pylon)


def build_yaw():
    g = 'Yaw'
    add(g, bm_prism(48, 0.70, YAW_Z - 0.01, YAW_Z + 0.035, caps='none'), 'Darker', bevel=0.0)
    add(g, bm_tube(48, 0.745, 0.60, YAW_Z + 0.025, 0.96), 'Dark', bevel=0.03, segs=3)
    for k in range(8):                       # glowing slots on the drum
        a = math.radians(22.5 + 45 * k)
        rot = RZ(math.degrees(a) - 90)
        add(g, bm_recessed(0.30, 0.05, 0.13, 0.03, 0.025), 'Darker', M(radial(a) * 0.74 + Z(0.845), rot), bevel=0.012, segs=2)
        add(g, bm_box(0.235, 0.02, 0.065), 'Glow', M(radial(a) * 0.75 + Z(0.845), rot), bevel=0.006, segs=1)
    add(g, bm_tube(48, 0.765, 0.56, 0.94, 0.985), 'Dark', bevel=0.015, segs=2)
    add(g, bm_prism(48, 0.60, 0.975, 1.035, caps='top'), 'Dark', bevel=0.02, segs=2)

    # pylon: foot block + beam leaning back to the pitch axis
    foot_z = 1.13
    add(g, bm_box(0.52, 0.60, 0.24), 'Dark', M(P(0, 0.06, foot_z)), bevel=0.045, segs=3)
    b0, b1 = (0.06, foot_z + 0.01), (TRUN[1], TRUN[2])
    df, dz = b1[0] - b0[0], b1[1] - b0[1]
    lean = math.degrees(math.atan2(-df, dz))
    beam_rot = RX(-lean)
    mid = P(0, (b0[0] + b1[0]) / 2, (b0[1] + b1[1]) / 2)
    add(g, bm_box(0.40, 0.34, 1.02), 'Dark', M(mid, beam_rot), bevel=0.04, segs=3)
    front_n = (beam_rot @ Vector((0, -1, 0, 0))).xyz
    low = P(0, b0[0] + df * 0.40, b0[1] + dz * 0.40)
    add(g, bm_recessed(0.24, 0.06, 0.46, 0.035, 0.025), 'Darker', M(low + front_n * 0.16, beam_rot @ RZ(180)), bevel=0.012, segs=2)
    for s in (-1, 1):
        add(g, bm_box(0.03, 0.24, 0.62), 'Darker', M(low + Vector((s * 0.205, 0, 0)), beam_rot), bevel=0.01, segs=2)
        rot = RY(90) if s > 0 else RY(-90)
        add(g, bm_prism(24, 0.10, 0.0, 0.045, caps='top'), 'Darker', M(P(s * 0.255, 0.06, foot_z), rot), bevel=0.012, segs=2)
        add(g, bm_prism(16, 0.045, 0.03, 0.07, caps='top'), 'Dark', M(P(s * 0.255, 0.06, foot_z), rot), bevel=0.008, segs=2)
        # stationary axle caps on both sides of the head
        add(g, bm_prism(32, 0.13, 0.0, 0.065, caps='top'), 'Dark', M(PT(s * 0.765, 0, 0), rot), bevel=0.015, segs=2)
        add(g, bm_prism(16, 0.05, 0.05, 0.085, caps='top'), 'Darker', M(PT(s * 0.765, 0, 0), rot), bevel=0.008, segs=2)

# ---------------------------------------------------------------- Pitch (gun head)


def build_pitch():
    g = 'Pitch'

    def side(u, v, w):
        return PT(w, u, v)

    add(g, bm_box(1.12, 1.58, 0.86), 'Dark', M(PT(0, -0.13, 0.07)), bevel=0.06, segs=3)   # stays under the cowl slopes
    cowl = [(0.74, 0.30), (0.74, 0.40), (0.50, 0.68), (-0.72, 0.70), (-1.00, 0.52), (-1.00, 0.30)]
    add(g, bm_extrude(cowl, -0.60, 0.60, side), 'Beige', bevel=0.05, segs=3)
    ridge = [(0.44, 0.62), (0.44, 0.64), (0.30, 0.80), (-0.66, 0.80), (-0.84, 0.66), (-0.84, 0.62)]
    for s in (-1, 1):
        add(g, bm_extrude(ridge, s * 0.14, s * 0.50, side), 'Beige', bevel=0.035, segs=3)
        for k in range(3):
            add(g, bm_box(0.24, 0.045, 0.03), 'Darker', M(PT(s * 0.32, -0.30 - 0.12 * k, 0.80)), bevel=0.008, segs=2)
    add(g, bm_box(0.28, 0.98, 0.09), 'Dark', M(PT(0, -0.19, 0.705)), bevel=0.02, segs=2)
    add(g, bm_recessed(0.20, 0.22, 0.13, 0.03, 0.02), 'Dark', M(PT(0, 0.17, 0.75), RZ(180)), bevel=0.02, segs=2)
    add(g, bm_box(0.13, 0.02, 0.06), 'Glow', M(PT(0, 0.265, 0.75)), bevel=0.006, segs=1)

    cheek = [(0.78, 0.34), (0.78, -0.06), (0.56, -0.30), (-0.36, -0.30), (-0.58, -0.12), (-0.98, -0.12), (-0.98, 0.34)]
    jamb = [(0.80, -0.12), (0.80, 0.32), (0.70, 0.37), (0.56, 0.37), (0.56, -0.12)]
    for s in (-1, 1):
        add(g, bm_extrude(cheek, s * 0.565, s * 0.66, side), 'Orange', bevel=0.035, segs=3)
        add(g, bm_extrude(jamb, s * 0.285, s * 0.62, side), 'Orange', bevel=0.03, segs=3)
        for k in range(3):                   # "///" marking
            f0 = -0.46 - 0.125 * k
            pts = [(f0, 0.07), (f0 - 0.065, 0.07), (f0 - 0.145, 0.27), (f0 - 0.08, 0.27)]
            add(g, bm_extrude(pts, s * 0.655, s * 0.671, side), 'Beige', bevel=0.004, segs=1)
        for fr, zr in ((0.68, 0.24), (0.68, -0.02), (-0.90, 0.24)):
            bolt(g, PT(s * 0.66, fr, zr), (s, 0, 0))
        rot = RY(90) if s > 0 else RY(-90)
        add(g, bm_prism(48, 0.36, 0.0, 0.10, caps='top'), 'Dark', M(PT(s * 0.64, 0, 0), rot), bevel=0.03, segs=3)
        add(g, bm_prism(48, 0.25, 0.09, 0.13, caps='top'), 'Darker', M(PT(s * 0.64, 0, 0), rot), bevel=0.015, segs=2)
        for k in range(6):
            a = 2 * math.pi * k / 6 + math.pi / 6
            bolt(g, PT(s * 0.742, 0.30 * math.cos(a), 0.30 * math.sin(a)), (s, 0, 0), r=0.026)
        add(g, bm_box(0.24, 0.09, 0.50), 'Orange', M(PT(s * 0.535, -0.985, 0.11)), bevel=0.03, segs=3)
    chin = [(0.80, -0.10), (0.80, -0.14), (0.62, -0.32), (0.48, -0.32), (0.48, -0.10)]
    add(g, bm_extrude(chin, -0.60, 0.60, side), 'Orange', bevel=0.03, segs=3)

    add(g, bm_tube(8, af(0.54), af(0.44), 0.0, 0.18), 'Dark', M(PT(0, 0.70, 0.10), ALONG_F), bevel=0.02, segs=2)
    add(g, bm_prism(8, af(0.46), 0.0, 0.05), 'Darker', M(PT(0, 0.65, 0.10), ALONG_F), bevel=0.01, segs=1)

    add(g, bm_recessed(0.84, 0.08, 0.58, 0.05, 0.03), 'Dark', M(PT(0, -0.99, 0.12)), bevel=0.02, segs=2)
    for zr in (0.27, 0.13, -0.01):
        add(g, bm_box(0.50, 0.02, 0.065), 'Glow', M(PT(0, -1.005, zr)), bevel=0.006, segs=1)
    add(g, bm_box(0.70, 0.60, 0.05), 'Darker', M(PT(0, 0.20, -0.37)), bevel=0.015, segs=2)

# ---------------------------------------------------------------- Barrel (recoils into the head)


def build_barrel():
    g = 'Barrel'

    def put(bm, mat, bevel, segs=2):
        add(g, bm, mat, M(PB(0, 0, 0), ALONG_F), bevel=bevel, segs=segs)

    put(bm_prism(8, af(0.40), 0.05, 0.80, caps='top'), 'Dark', 0.022, 3)    # rear end always stays inside the head
    put(bm_prism(8, af(0.43), 0.78, 0.84), 'Darker', 0.012)
    put(bm_prism(8, af(0.36), 0.82, 1.42), 'Dark', 0.022, 3)
    put(bm_prism(8, af(0.40), 1.36, 1.42), 'Darker', 0.012)
    put(bm_tube(8, af(0.54), af(0.34), 1.40, 1.76), 'Orange', 0.035, 3)
    put(bm_tube(8, af(0.355), af(0.30), 1.68, 1.79), 'Darker', 0.008)
    put(bm_tube(8, af(0.48), af(0.30), 1.74, 1.80), 'Darker', 0.015)
    put(bm_prism(8, af(0.31), 1.70, 1.745, caps='top'), 'Lens', 0.008, 1)
    for s in (-1, 1):
        rot = RZ(-90) if s > 0 else RZ(90)
        add(g, bm_recessed(0.44, 0.04, 0.11, 0.025, 0.02), 'Darker', M(PB(s * 0.18, 1.11, 0), rot), bevel=0.01, segs=2)
        add(g, bm_box(0.38, 0.02, 0.06), 'Glow', M(PB(s * 0.185, 1.11, 0), rot), bevel=0.005, segs=1)
        bolt(g, PB(s * 0.20, 0.59, 0), (s, 0, 0))
        for zb in (-0.07, 0.07):
            bolt(g, PB(s * 0.27, 1.58, zb), (s, 0, 0), r=0.024)
    for fb in (0.50, 0.68):
        bolt(g, PB(0, fb, 0.20), (0, 0, 1))
    for fb in (1.48, 1.68):
        for x in (-0.07, 0.07):
            bolt(g, PB(x, fb, 0.27), (0, 0, 1), r=0.024)

# ---------------------------------------------------------------- assembly


def apply_and_join(objs, name):
    for ob in objs:
        with bpy.context.temp_override(object=ob, active_object=ob, selected_objects=[ob], selected_editable_objects=[ob]):
            for m in list(ob.modifiers):
                bpy.ops.object.modifier_apply(modifier=m.name)
    target = objs[0]
    with bpy.context.temp_override(object=target, active_object=target, selected_objects=objs, selected_editable_objects=objs):
        bpy.ops.object.join()
    target.name = name
    target.data.name = name
    return target


def empty(name, parent, loc):
    e = bpy.data.objects.new(name, None)
    e.empty_display_type = 'ARROWS'
    e.empty_display_size = 0.35
    scene.collection.objects.link(e)
    e.parent = parent
    e.location = loc
    return e


def assemble():
    yaw_p, pitch_p, bar_p, muz_p = P(0, 0, YAW_Z), PT(0, 0, 0), PB(0, 0, 0), PB(0, MUZZLE_FB, 0)
    yaw = empty("Yaw", None, yaw_p)
    pitch = empty("Pitch", yaw, pitch_p - yaw_p)
    barrel = empty("Barrel", pitch, bar_p - pitch_p)
    muzzle = empty("Muzzle", barrel, muz_p - bar_p)
    meshes = []
    for group, parent, pivot, name in (('Base', None, Vector(), "Base"), ('Yaw', yaw, yaw_p, "Yaw_Mesh"),
                                       ('Pitch', pitch, pitch_p, "Pitch_Mesh"), ('Barrel', barrel, bar_p, "Barrel_Mesh")):
        ob = apply_and_join(GROUPS[group], name)
        ob.data.transform(Matrix.Translation(-pivot))
        ob.parent = parent
        ob.location = (0, 0, 0)
        meshes.append(ob)
    return meshes, dict(Yaw=yaw, Pitch=pitch, Barrel=barrel, Muzzle=muzzle)

# ---------------------------------------------------------------- UV + bake


def select_only(objs, active):
    for o in scene.objects:
        o.select_set(False)
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = active


def unwrap(meshes):
    select_only(meshes, meshes[0])
    bpy.ops.object.mode_set(mode='EDIT')
    bpy.ops.mesh.select_all(action='SELECT')
    bpy.ops.uv.smart_project(angle_limit=math.radians(60), island_margin=0.003, area_weight=0.0,
                             correct_aspect=True, scale_to_bounds=False)
    scene.tool_settings.use_uv_select_sync = True
    try:
        bpy.ops.uv.pack_islands(rotate=True, margin=0.003, shape_method='CONCAVE')
    except Exception as e:
        log("  pack_islands fallback:", e)
        bpy.ops.uv.pack_islands(rotate=True, margin=0.003)
    bpy.ops.object.mode_set(mode='OBJECT')
    total = 0.0
    for ob in meshes:
        me = ob.data
        uv = np.zeros(len(me.loops) * 2)
        me.uv_layers.active.data.foreach_get("uv", uv)
        uv = uv.reshape(-1, 2)
        area = 0.0
        for poly in me.polygons:
            idx = list(poly.loop_indices)
            if len(idx) < 3:
                continue
            p0 = uv[idx[0]]
            for i in range(1, len(idx) - 1):
                a, b = uv[idx[i]] - p0, uv[idx[i + 1]] - p0
                area += abs(a[0] * b[1] - a[1] * b[0]) * 0.5
        total += area
        log(f"  {ob.name}: {len(me.polygons)} tris, uv bounds {uv.min(0).round(3)}..{uv.max(0).round(3)}, uv area {area:.3f}")
    log(f"  total uv area {total:.3f} (must stay below 1 => islands share one atlas)")


def new_image(name, colorspace, alpha=False):
    img = bpy.data.images.new(name, TEX, TEX, alpha=alpha, float_buffer=False)
    img.colorspace_settings.name = colorspace
    return img


def bake_tree(mat, mode, target):
    p = PAL[mat.name]
    nt = mat.node_tree
    nodes, links = nt.nodes, nt.links
    nodes.clear()
    out = nodes.new('ShaderNodeOutputMaterial')
    em = nodes.new('ShaderNodeEmission')
    links.new(em.outputs[0], out.inputs['Surface'])
    tex = nodes.new('ShaderNodeTexImage')
    tex.image = target
    tex.select = True
    nodes.active = tex
    glow = 'glow' in p

    def const(v):
        em.inputs['Color'].default_value = (*v, 1.0)

    def math_node(op, a, b=None, c=None):
        n = nodes.new('ShaderNodeMath')
        n.operation = op
        n.use_clamp = False
        for i, v in enumerate((a, b, c)):
            if v is None:
                continue
            if isinstance(v, (int, float)):
                n.inputs[i].default_value = v
            else:
                links.new(v, n.inputs[i])
        return n.outputs[0]

    def vec_node(op, a, b=None, scale=None):
        n = nodes.new('ShaderNodeVectorMath')
        n.operation = op
        links.new(a, n.inputs[0])
        if b is not None:
            if isinstance(b, tuple):
                n.inputs[1].default_value = b
            else:
                links.new(b, n.inputs[1])
        if scale is not None:
            links.new(scale, n.inputs['Scale'])
        return n.outputs[0]

    if mode == 'METAL':
        const((p['metal'],) * 3)
        return
    if mode == 'SMOOTH':
        const((p['smooth'],) * 3)
        return
    if mode == 'EMIT':
        const(lin(p['glow']) if glow else (0.0, 0.0, 0.0))
        return
    # COLOR: albedo with baked ambient occlusion, soft top light, faint paint noise and lighter worn edges
    if glow:
        const(lin(p['color']))
        return
    rgb = nodes.new('ShaderNodeRGB')
    rgb.outputs[0].default_value = (*lin(p['color']), 1.0)
    ao = nodes.new('ShaderNodeAmbientOcclusion')
    ao.samples = 16
    ao.inputs['Distance'].default_value = 0.30
    aof = math_node('MULTIPLY_ADD', ao.outputs['AO'], p['ao'], 1.0 - p['ao'])
    geo = nodes.new('ShaderNodeNewGeometry')
    sep = nodes.new('ShaderNodeSeparateXYZ')
    links.new(geo.outputs['Normal'], sep.inputs[0])
    grad = math_node('MULTIPLY_ADD', sep.outputs['Z'], 0.07, 0.97)
    tc = nodes.new('ShaderNodeTexCoord')
    noise = nodes.new('ShaderNodeTexNoise')
    noise.inputs['Scale'].default_value = 3.0
    noise.inputs['Detail'].default_value = 4.0
    links.new(tc.outputs['Object'], noise.inputs['Vector'])
    nf = math_node('MULTIPLY_ADD', noise.outputs['Fac'], 0.10, 0.95)
    col = vec_node('SCALE', rgb.outputs[0], scale=aof)
    col = vec_node('SCALE', col, scale=grad)
    col = vec_node('SCALE', col, scale=nf)
    edge_ao = nodes.new('ShaderNodeAmbientOcclusion')
    edge_ao.inside = True
    edge_ao.only_local = True
    edge_ao.samples = 16
    edge_ao.inputs['Distance'].default_value = 0.02
    convex = math_node('SUBTRACT', 1.0, edge_ao.outputs['AO'])
    mr = nodes.new('ShaderNodeMapRange')
    mr.inputs['From Min'].default_value = 0.25
    mr.inputs['From Max'].default_value = 0.75
    links.new(convex, mr.inputs['Value'])
    edge = math_node('MULTIPLY', mr.outputs['Result'], p['edge'])
    lighter = vec_node('MULTIPLY_ADD', col, (0.6, 0.6, 0.6))
    lighter.node.inputs[2].default_value = (0.4, 0.4, 0.4)
    diff = vec_node('SUBTRACT', lighter, col)
    final = vec_node('ADD', col, vec_node('SCALE', diff, scale=edge))
    links.new(final, em.inputs['Color'])


def bake(meshes):
    scene.render.engine = 'CYCLES'
    prefs = bpy.context.preferences.addons['cycles'].preferences
    try:
        prefs.compute_device_type = 'OPTIX'
        prefs.refresh_devices()
        for d in prefs.devices:
            d.use = d.type == 'OPTIX'
        scene.cycles.device = 'GPU'
    except Exception as e:
        log("GPU unavailable, baking on CPU:", e)
    scene.render.bake.margin = 8
    scene.render.bake.margin_type = 'EXTEND'
    imgs = {
        'COLOR': new_image(f"T_{NAME}_BaseColor", 'sRGB'),
        'METAL': new_image(f"T_{NAME}_Metal_tmp", 'Non-Color'),
        'SMOOTH': new_image(f"T_{NAME}_Smooth_tmp", 'Non-Color'),
        'EMIT': new_image(f"T_{NAME}_Emission", 'sRGB'),
    }
    select_only(meshes, meshes[0])
    for mode, img in imgs.items():
        for mat in MAT.values():
            bake_tree(mat, mode, img)
        scene.cycles.samples = SAMPLES if mode == 'COLOR' else 4
        t = time.time()
        bpy.ops.object.bake(type='EMIT', margin=8, use_clear=True, target='IMAGE_TEXTURES')
        log(f"  baked {mode} in {time.time() - t:.1f}s")

    # metallic in RGB, smoothness in alpha (URP Lit metallic map layout)
    n = TEX * TEX * 4
    m, s = np.empty(n, np.float32), np.empty(n, np.float32)
    imgs['METAL'].pixels.foreach_get(m)
    imgs['SMOOTH'].pixels.foreach_get(s)
    ms = m.copy().reshape(-1, 4)
    ms[:, 3] = s.reshape(-1, 4)[:, 0]
    msimg = new_image(f"T_{NAME}_MetallicSmoothness", 'Non-Color', alpha=True)
    msimg.pixels.foreach_set(ms.ravel())
    # glTF layout: R = occlusion (already baked into the albedo), G = roughness, B = metallic
    orm = np.ones_like(ms)
    orm[:, 1] = 1.0 - ms[:, 3]
    orm[:, 2] = ms[:, 0]
    ormimg = new_image(f"T_{NAME}_ORM", 'Non-Color')
    ormimg.pixels.foreach_set(orm.ravel())
    bpy.data.images.remove(imgs['METAL'])
    bpy.data.images.remove(imgs['SMOOTH'])
    return imgs['COLOR'], msimg, ormimg, imgs['EMIT']


def final_material(meshes, color, orm, emit):
    mat = bpy.data.materials.new(f"M_{NAME}")
    nt = mat.node_tree
    nodes, links = nt.nodes, nt.links
    bsdf = nodes.get("Principled BSDF") or nodes.new('ShaderNodeBsdfPrincipled')

    def tex(img, y):
        n = nodes.new('ShaderNodeTexImage')
        n.image = img
        n.location = (-700, y)
        return n
    tc, tm, te = tex(color, 300), tex(orm, 0), tex(emit, -300)
    links.new(tc.outputs['Color'], bsdf.inputs['Base Color'])
    sep = nodes.new('ShaderNodeSeparateColor')
    links.new(tm.outputs['Color'], sep.inputs[0])
    links.new(sep.outputs['Green'], bsdf.inputs['Roughness'])
    links.new(sep.outputs['Blue'], bsdf.inputs['Metallic'])
    links.new(te.outputs['Color'], bsdf.inputs['Emission Color'])
    bsdf.inputs['Emission Strength'].default_value = 2.5
    for ob in meshes:
        me = ob.data
        me.materials.clear()
        me.materials.append(mat)
        me.polygons.foreach_set("material_index", [0] * len(me.polygons))
    return mat


def save_image(img, path):
    img.filepath_raw = path
    img.file_format = 'PNG'
    img.save()
    log("  wrote", path)

# ---------------------------------------------------------------- preview renders


def look_at(cam, target):
    d = Vector(target) - cam.location
    cam.rotation_euler = d.to_track_quat('-Z', 'Y').to_euler()


def setup_preview():
    scene.render.engine = 'BLENDER_EEVEE'
    try:
        scene.eevee.taa_render_samples = 64
        scene.eevee.use_raytracing = True
    except Exception:
        pass
    scene.view_settings.view_transform = 'Standard'
    scene.view_settings.look = 'None'
    world = bpy.data.worlds.new("Studio")
    scene.world = world
    bg = world.node_tree.nodes.get("Background")
    bg.inputs[0].default_value = (*lin('#D9D0D2'), 1.0)
    bg.inputs[1].default_value = 0.9
    floor = bpy.data.meshes.new("Floor")
    bmf = bm_box(40, 40, 0.02)
    bmesh.ops.translate(bmf, vec=(0, 0, -0.011), verts=bmf.verts)
    bmf.to_mesh(floor)
    bmf.free()
    fm = bpy.data.materials.new("FloorMat")
    fb = fm.node_tree.nodes.get("Principled BSDF")
    fb.inputs['Base Color'].default_value = (*lin('#CFC6C8'), 1.0)
    fb.inputs['Roughness'].default_value = 0.9
    floor.materials.append(fm)
    fo = bpy.data.objects.new("Floor", floor)
    scene.collection.objects.link(fo)

    def light(name, kind, energy, loc, size=None, angle=None):
        ld = bpy.data.lights.new(name, kind)
        ld.energy = energy
        if size is not None:
            ld.size = size
        if angle is not None:
            ld.angle = math.radians(angle)
        lo = bpy.data.objects.new(name, ld)
        scene.collection.objects.link(lo)
        lo.location = loc
        look_at(lo, (0, 0, 1.2))
        return lo
    light("Key", 'SUN', 3.2, (-4, -6, 9), angle=12)
    light("Fill", 'AREA', 900, (7, -3, 3), size=6)
    light("Rim", 'AREA', 1400, (-2, 7, 6), size=5)
    cd = bpy.data.cameras.new("Cam")
    cd.lens = 85
    cam = bpy.data.objects.new("Cam", cd)
    scene.collection.objects.link(cam)
    scene.camera = cam
    return cam, fo


def render_view(cam, direction, dist, size, path, target=(0, 0, 1.30)):
    d = Vector(direction).normalized()
    cam.location = Vector(target) + d * dist
    look_at(cam, target)
    scene.render.resolution_x = scene.render.resolution_y = size
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)


def load_pixels(path):
    img = bpy.data.images.load(path)
    w, h = img.size
    px = np.empty(w * h * 4, np.float32)
    img.pixels.foreach_get(px)
    bpy.data.images.remove(img)
    return px.reshape(h, w, 4)


def compose(path, tiles, width, height):
    canvas = np.ones((height, width, 4), np.float32)
    for tile_path, x, y in tiles:          # x, y from the top-left corner
        px = load_pixels(tile_path)
        h, w = px.shape[:2]
        canvas[height - y - h:height - y, x:x + w] = px
    img = bpy.data.images.new("sheet", width, height, alpha=False)
    img.pixels.foreach_set(canvas.ravel())
    img.filepath_raw = path
    img.file_format = 'PNG'
    img.save()
    bpy.data.images.remove(img)
    log("  wrote", path)


def renders(rig):
    os.makedirs(RENDERS, exist_ok=True)
    cam, floor = setup_preview()
    tmp = os.path.join(RENDERS, "_tiles")
    os.makedirs(tmp, exist_ok=True)
    views = [
        ("main", (0.78, -0.62, 0.42), 11.5, 1200),     # right-front, barrel to the left like the concept
        ("side", (1.0, 0.0, 0.10), 10.5, 600),
        ("rear", (-0.25, 1.0, 0.25), 10.5, 600),
    ]
    paths = {}
    for name, d, dist, size in views:
        paths[name] = os.path.join(tmp, name + ".png")
        render_view(cam, d, dist, size, paths[name])
    compose(os.path.join(RENDERS, "EnergyTurret_sheet.png"),
            [(paths["main"], 0, 0), (paths["side"], 1200, 0), (paths["rear"], 1200, 600)], 1800, 1200)

    yaw, pitch, barrel = rig['Yaw'], rig['Pitch'], rig['Barrel']
    poses = [
        ("pose_up", 30, -40, 0.0),
        ("pose_down", -35, 28, 0.0),
        ("pose_recoil", 0, 0, 0.22),
        ("pose_game", 0, 18, 0.0),
    ]
    tiles = []
    for i, (name, yaw_deg, pitch_deg, recoil) in enumerate(poses):
        yaw.rotation_euler = (0, 0, math.radians(yaw_deg))
        pitch.rotation_euler = (math.radians(pitch_deg), 0, 0)
        barrel.location = PB(0, 0, 0) - PT(0, 0, 0) + Vector((0, recoil, 0))
        p = os.path.join(tmp, name + ".png")
        d = (0.55, -0.5, 1.05) if name == "pose_game" else (1.0, -0.12, 0.18)
        render_view(cam, d, 11.5, 600, p)
        tiles.append((p, 600 * i, 0))
    compose(os.path.join(RENDERS, "EnergyTurret_poses.png"), tiles, 2400, 600)
    yaw.rotation_euler = (0, 0, 0)
    pitch.rotation_euler = (0, 0, 0)
    barrel.location = PB(0, 0, 0) - PT(0, 0, 0)
    bpy.data.objects.remove(floor)

# ---------------------------------------------------------------- main


def main():
    log("building parts")
    build_base()
    build_yaw()
    build_pitch()
    build_barrel()
    log(f"  {_count[0]} pieces")
    meshes, rig = assemble()
    log("unwrapping")
    unwrap(meshes)
    log("baking")
    color, ms, orm, emit = bake(meshes)
    final_material(meshes, color, orm, emit)
    tris = sum(len(o.data.polygons) for o in meshes)
    log(f"triangles: {tris}")
    if ASSETS:
        os.makedirs(ASSETS, exist_ok=True)
        save_image(color, os.path.join(ASSETS, f"T_{NAME}_BaseColor.png"))
        save_image(ms, os.path.join(ASSETS, f"T_{NAME}_MetallicSmoothness.png"))
        save_image(orm, os.path.join(ASSETS, f"T_{NAME}_ORM.png"))
        save_image(emit, os.path.join(ASSETS, f"T_{NAME}_Emission.png"))
        select_only(meshes + list(rig.values()), meshes[0])
        bpy.ops.export_scene.fbx(
            filepath=os.path.join(ASSETS, f"{NAME}.fbx"), use_selection=True, object_types={'EMPTY', 'MESH'},
            apply_unit_scale=True, apply_scale_options='FBX_SCALE_ALL', axis_forward='-Z', axis_up='Y',
            bake_space_transform=True, use_mesh_modifiers=False, mesh_smooth_type='OFF', use_tspace=False,
            add_leaf_bones=False, bake_anim=False, path_mode='STRIP', embed_textures=False, use_custom_props=False)
        log("  wrote fbx")
        select_only(meshes + list(rig.values()), meshes[0])
        bpy.ops.export_scene.gltf(
            filepath=os.path.join(ASSETS, f"{NAME}.glb"), export_format='GLB', use_selection=True,
            export_image_format='JPEG', export_image_quality=92, export_apply=False, export_animations=False,
            export_cameras=False, export_lights=False, export_yup=True)
        log("  wrote glb (web viewer)")
    if RENDERS:
        log("rendering previews")
        renders(rig)
    for img in (color, ms, orm, emit):
        img.pack()
    bpy.ops.wm.save_as_mainfile(filepath=BLEND)
    log("saved", BLEND)


main()
