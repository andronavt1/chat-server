#!/usr/bin/env python3
"""
Builds a detailed clothed human character in Blender (via the `bpy` module)
and exports:
  models/human_clothed.glb    — the deliverable (glTF Binary)
  models/human_clothed.blend  — native Blender project
  models/preview_front.png    — Cycles render (front)
  models/preview_3q.png       — Cycles render (3/4 view)

Run with a Python that has `bpy` (Blender 4.2):
    LD_LIBRARY_PATH=<stub-libs> /path/to/venv/bin/python tools/build_human_blender.py

Geometry approach (all procedural, no external assets):
  * elliptical lofts along Z for torso / pelvis / neck (Catmull-Rom profiles)
  * tube lofts along Catmull-Rom splines for arms, legs, fingers, straps,
    hair strands, trims — elliptical cross-sections, capped ends
  * parametric head: jaw taper, flattened face, cheekbones
  * double-walled partial loft for the open jacket and hair cap (with rims)
  * superellipsoids for bag / buckles / phone-like boxes
  * smooth shading everywhere; vertices welded at seams/poles
Character faces +Y in Blender space (= +Z in glTF), Z-up, ~1.72 m tall.
"""
import bpy
import bmesh
import math
import os
from mathutils import Vector, Matrix

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT_DIR = os.path.join(ROOT, "models")
os.makedirs(OUT_DIR, exist_ok=True)
GLB_PATH = os.path.join(OUT_DIR, "human_clothed.glb")
BLEND_PATH = os.path.join(OUT_DIR, "human_clothed.blend")

# ---------------------------------------------------------------- math utils
def V(x, y, z): return Vector((x, y, z))
def clamp01(x): return max(0.0, min(1.0, x))
def smoothstep(a, b, x):
    t = clamp01((x - a) / (b - a))
    return t * t * (3 - 2 * t)

def catmull_scalar(p0, p1, p2, p3, t):
    t2 = t * t; t3 = t2 * t
    return 0.5 * ((2 * p1) + (-p0 + p2) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t2 + (-p0 + 3 * p1 - 3 * p2 + p3) * t3)

def catmull_vec(points, samples_per_seg):
    pts = [points[0]] + list(points) + [points[-1]]
    out = []
    for s in range(len(points) - 1):
        p0, p1, p2, p3 = pts[s], pts[s + 1], pts[s + 2], pts[s + 3]
        for i in range(samples_per_seg):
            t = i / samples_per_seg
            out.append(tuple(catmull_scalar(p0[k], p1[k], p2[k], p3[k], t) for k in range(3)))
    out.append(points[-1])
    return out

def catmull_tuple_list(items, samples_per_seg):
    """items: list of tuples (all same length); Catmull-Rom per component."""
    ext = [items[0]] + list(items) + [items[-1]]
    out = []
    for s in range(len(items) - 1):
        for i in range(samples_per_seg):
            t = i / samples_per_seg
            out.append(tuple(catmull_scalar(ext[s][k], ext[s + 1][k], ext[s + 2][k], ext[s + 3][k], t)
                             for k in range(len(items[0]))))
    out.append(items[-1])
    return out

def rot_matrix(euler_deg):
    rx, ry, rz = [math.radians(a) for a in euler_deg]
    return Matrix.Rotation(rz, 3, 'Z') @ Matrix.Rotation(ry, 3, 'Y') @ Matrix.Rotation(rx, 3, 'X')

def frame_for_tangent(t):
    """Orthonormal (A, B) perpendicular to unit tangent t."""
    ref = Vector((1, 0, 0)) if abs(t.x) < 0.95 else Vector((0, 1, 0))
    a = t.cross(ref); a.normalize()
    b = a.cross(t); b.normalize()
    return a, b

# ---------------------------------------------------------------- mesh builder
class Builder:
    def __init__(self):
        self.verts = []
        self.faces = []
        self.uvs = []
        self.fmat = []  # material index per face

    def quad(self, a, b, c, d, mat=0):
        self.faces.append((a, b, c, d)); self.fmat.append(mat)

    def tri(self, a, b, c, mat=0):
        self.faces.append((a, b, c)); self.fmat.append(mat)

    def grid(self, rows, wrap_u=False, flip=False, mat=0):
        """rows: list of rows, each a list of (pos_tuple, uv_tuple). Returns index grid."""
        idx = []
        for row in rows:
            r = []
            for p, uv in row:
                r.append(len(self.verts)); self.verts.append(p); self.uvs.append(uv)
            idx.append(r)
        nu = len(rows[0]); nv = len(rows)
        imax = nu if wrap_u else nu - 1
        for j in range(nv - 1):
            for i in range(imax):
                i2 = (i + 1) % nu if wrap_u else i + 1
                q = [idx[j][i], idx[j][i2], idx[j + 1][i2], idx[j + 1][i]]
                if flip: q.reverse()
                self.faces.append(tuple(q)); self.fmat.append(mat)
        return idx

    def transform_range(self, start, matrix, offset):
        for i in range(start, len(self.verts)):
            p = matrix @ Vector(self.verts[i])
            self.verts[i] = (p.x + offset.x, p.y + offset.y, p.z + offset.z)

    def weld(self):
        key_to_idx = {}
        remap = []
        new_v = []; new_uv = []
        for p, uv in zip(self.verts, self.uvs):
            k = (round(p[0], 5), round(p[1], 5), round(p[2], 5))
            if k in key_to_idx:
                remap.append(key_to_idx[k])
            else:
                key_to_idx[k] = len(new_v); remap.append(len(new_v))
                new_v.append(p); new_uv.append(uv)
        new_f = []; new_m = []
        for f, m in zip(self.faces, self.fmat):
            nf = []
            for vi in f:
                r = remap[vi]
                if not nf or nf[-1] != r: nf.append(r)
            if len(nf) > 1 and nf[0] == nf[-1]: nf.pop()
            if len(set(nf)) >= 3 and len(nf) in (3, 4):
                new_f.append(tuple(nf)); new_m.append(m)
        self.verts, self.uvs, self.faces, self.fmat = new_v, new_uv, new_f, new_m

# ---------------------------------------------------------------- materials
def srgb(c):
    return tuple(pow(max(0.0, min(1.0, x)), 2.2) for x in c)

MATS = {}
def make_mat(name, rgb, rough=0.7, metal=0.0, emission=None, emission_strength=0.0):
    if name in MATS: return MATS[name]
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    bsdf = m.node_tree.nodes["Principled BSDF"]
    lin = srgb(rgb)
    bsdf.inputs["Base Color"].default_value = (*lin, 1.0)
    bsdf.inputs["Roughness"].default_value = rough
    bsdf.inputs["Metallic"].default_value = metal
    if "Subsurface Weight" in bsdf.inputs:
        bsdf.inputs["Subsurface Weight"].default_value = 0.12
        if "Subsurface Color" in bsdf.inputs:
            bsdf.inputs["Subsurface Color"].default_value = (*lin, 1.0)
    if emission is not None:
        if "Emission Color" in bsdf.inputs:
            bsdf.inputs["Emission Color"].default_value = (*srgb(emission), 1.0)
            bsdf.inputs["Emission Strength"].default_value = emission_strength
    m.diffuse_color = (*rgb, 1.0)
    MATS[name] = m
    return m

SKIN   = None; HAIR = None  # filled in main()

# ---------------------------------------------------------------- finish / create object
COLLECTION = None
def finish(name, builder, materials, smooth=True):
    builder.weld()
    mesh = bpy.data.meshes.new(name + "Mesh")
    mesh.from_pydata(builder.verts, [], builder.faces)
    mesh.update()
    if builder.uvs and len(builder.uvs) == len(builder.verts):
        layer = mesh.uv_layers.new(name="UVMap")
        for loop in mesh.loops:
            layer.data[loop.index].uv = builder.uvs[loop.vertex_index]
    if isinstance(materials, (list, tuple)):
        for mm in materials: mesh.materials.append(mm)
    else:
        mesh.materials.append(materials)
    obj = bpy.data.objects.new(name, mesh)
    COLLECTION.objects.link(obj)
    if smooth:
        for p in mesh.polygons: p.use_smooth = True
    if isinstance(materials, (list, tuple)) and len(materials) > 1:
        for poly, mi in zip(mesh.polygons, builder.fmat):
            poly.material_index = min(mi, len(materials) - 1)
    # consistent outward normals for the closed shell
    bm = bmesh.new(); bm.from_mesh(mesh)
    try:
        bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
    except Exception as e:
        print("recalc normals failed for", name, e)
    bm.to_mesh(mesh); bm.free()
    mesh.update()
    return obj

# ---------------------------------------------------------------- primitive generators
def grid_param(builder, nu, nv, func, wrap_u=True, flip=False, mat=0):
    rows = []
    for j in range(nv + 1):
        v = j / nv
        row = []
        cols = nu if wrap_u else nu + 1
        for i in range(cols):
            u = i / nu
            row.append((func(u, v), (u, v)))
        rows.append(row)
    return builder.grid(rows, wrap_u=wrap_u, flip=flip, mat=mat)

def ellipsoid(builder, center, radii, euler=(0, 0, 0), nu=28, nv=20, mat=0):
    m = rot_matrix(euler); c = Vector(center)
    def f(u, v):
        phi = v * math.pi
        th = u * math.pi * 2
        p = Vector((radii[0] * math.sin(phi) * math.cos(th),
                    radii[1] * math.sin(phi) * math.sin(th),
                    radii[2] * math.cos(phi)))
        p = m @ p + c
        return (p.x, p.y, p.z)
    return grid_param(builder, nu, nv, f, wrap_u=True, flip=False, mat=mat)

def superellipsoid(builder, center, radii, euler=(0, 0, 0), exp=0.62, nu=24, nv=16, mat=0):
    m = rot_matrix(euler); c = Vector(center)
    def spow(s, e):
        return math.copysign(abs(s) ** e, s) if s != 0 else 0.0
    def f(u, v):
        eta = (v - 0.5) * math.pi
        om = u * math.pi * 2
        p = Vector((radii[0] * spow(math.cos(eta), exp) * spow(math.cos(om), exp),
                    radii[1] * spow(math.cos(eta), exp) * spow(math.sin(om), exp),
                    radii[2] * spow(math.sin(eta), exp)))
        p = m @ p + c
        return (p.x, p.y, p.z)
    return grid_param(builder, nu, nv, f, wrap_u=True, flip=False, mat=mat)

def tube(builder, points, radii, segs=24, sub=5, caps=True, mat=0):
    """Tube along a Catmull-Rom spline. radii: scalar, (rA, rB) tuple, or list thereof per point."""
    pts = catmull_vec([tuple(p) for p in points], sub)
    if isinstance(radii, (int, float)):
        radii_list = [(radii, radii)] * len(pts)
    elif isinstance(radii, tuple):
        radii_list = [radii] * len(pts)
    else:
        radii_list = catmull_tuple_list([r if isinstance(r, tuple) else (r, r) for r in radii], sub)
    rows = []
    n = len(pts)
    for j, p in enumerate(pts):
        p0 = Vector(pts[max(0, j - 1)]); p1 = Vector(pts[min(n - 1, j + 1)])
        t = p1 - p0
        if t.length < 1e-8: t = Vector((0, 0, 1))
        t.normalize()
        a, b = frame_for_tangent(t)
        ra, rb = radii_list[j]
        row = []
        for i in range(segs):
            th = i / segs * math.pi * 2
            off = a * (math.cos(th) * ra) + b * (math.sin(th) * rb)
            q = Vector(p) + off
            row.append(((q.x, q.y, q.z), (i / segs, j / max(1, n - 1))))
        rows.append(row)
    idx = builder.grid(rows, wrap_u=True, flip=False, mat=mat)
    if caps:
        for end_j, flip in ((0, True), (n - 1, False)):
            cidx = len(builder.verts)
            builder.verts.append(pts[end_j]); builder.uvs.append((0.5, 0.5 if end_j == 0 else 1.0))
            ring = idx[end_j]
            for i in range(segs):
                i2 = (i + 1) % segs
                if flip: builder.tri(cidx, ring[i2], ring[i], mat)
                else: builder.tri(cidx, ring[i], ring[i2], mat)
    return idx

def ring_around(builder, center, tangent, R, r, nu=28, nv=12, mat=0):
    t = Vector(tangent).normalized()
    a, b = frame_for_tangent(t)
    c = Vector(center)
    rows = []
    for j in range(nv):
        psi = j / nv * math.pi * 2
        row = []
        for i in range(nu):
            th = i / nu * math.pi * 2
            radial = a * math.cos(th) + b * math.sin(th)
            q = c + radial * (R + r * math.cos(psi)) + t * (r * math.sin(psi))
            row.append(((q.x, q.y, q.z), (i / nu, j / nv)))
        rows.append(row)
    return builder.grid(rows, wrap_u=True, flip=False, mat=mat)

def torus(builder, center, ax, ay, az, R, r, nu=28, nv=14, mat=0):
    ax, ay, az = Vector(ax), Vector(ay), Vector(az)
    c = Vector(center)
    rows = []
    for j in range(nv):
        psi = j / nv * math.pi * 2
        row = []
        for i in range(nu):
            th = i / nu * math.pi * 2
            q = c + ax * ((R + r * math.cos(psi)) * math.cos(th)) + ay * ((R + r * math.cos(psi)) * math.sin(th)) + az * (r * math.sin(psi))
            row.append(((q.x, q.y, q.z), (i / nu, j / nv)))
        rows.append(row)
    # wrap in v too: duplicate first row as last (seam verts distinct; weld() will merge)
    rows.append(rows[0])
    return builder.grid(rows, wrap_u=True, flip=False, mat=mat)

def loft(builder, profile, segs=48, sub=3, caps=True, mat=0):
    """Full elliptical loft. profile: [(z, rx, ry, cx, cy), ...]"""
    samples = catmull_tuple_list(profile, sub)
    rows = []
    for (z, rx, ry, cx, cy) in samples:
        row = []
        for i in range(segs):
            th = i / segs * math.pi * 2
            row.append(((cx + math.cos(th) * rx, cy + math.sin(th) * ry, z), (i / segs, z)))
        rows.append(row)
    idx = builder.grid(rows, wrap_u=True, flip=False, mat=mat)
    if caps:
        for end_j, flip in ((0, True), (len(samples) - 1, False)):
            z, rx, ry, cx, cy = samples[end_j]
            cidx = len(builder.verts)
            builder.verts.append((cx, cy, z)); builder.uvs.append((0.5, 0.5))
            ring = idx[end_j]
            for i in range(segs):
                i2 = (i + 1) % segs
                if flip: builder.tri(cidx, ring[i2], ring[i], mat)
                else: builder.tri(cidx, ring[i], ring[i2], mat)
    return idx, samples

def partial_loft_double(builder, profile, theta0, theta1, wall, segs_theta=56, sub=3, mat_out=0, mat_in=1):
    """Open-front jacket shell: outer + inner grids stitched at all boundaries (closed solid)."""
    samples = catmull_tuple_list(profile, sub)
    def make_rows(r_scale, flip, mat):
        rows = []
        for (z, rx, ry, cx, cy) in samples:
            row = []
            for i in range(segs_theta + 1):
                th = theta0 + (theta1 - theta0) * i / segs_theta
                row.append(((cx + math.cos(th) * (rx + r_scale), cy + math.sin(th) * (ry + r_scale), z),
                            (i / segs_theta, z)))
            rows.append(row)
        return builder.grid(rows, wrap_u=False, flip=flip, mat=mat)
    idx_o = make_rows(0.0, False, mat_out)
    idx_i = make_rows(-wall, True, mat_in)
    nv = len(samples); nu = segs_theta + 1
    for j in range(nv - 1):
        builder.quad(idx_o[j][0], idx_i[j][0], idx_i[j + 1][0], idx_o[j + 1][0], mat_out)
        builder.quad(idx_o[j][nu - 1], idx_o[j + 1][nu - 1], idx_i[j + 1][nu - 1], idx_i[j][nu - 1], mat_out)
    for i in range(nu - 1):
        builder.quad(idx_o[0][i], idx_o[0][i + 1], idx_i[0][i + 1], idx_i[0][i], mat_out)
        builder.quad(idx_o[nv - 1][i], idx_i[nv - 1][i], idx_i[nv - 1][i + 1], idx_o[nv - 1][i + 1], mat_out)
    return samples

def elliptical_torus(builder, z, rx, ry, cx, cy, r_tube, nu=48, nv=12, mat=0, y_wobble=0.0):
    rows = []
    for j in range(nv):
        psi = j / nv * math.pi * 2
        row = []
        for i in range(nu):
            th = i / nu * math.pi * 2
            # ring point + radial/up tube circle
            px, py = cx + math.cos(th) * rx, cy + math.sin(th) * ry
            radial = Vector((math.cos(th), math.sin(th), 0))
            q = Vector((px, py, z)) + radial * (r_tube * math.cos(psi)) + Vector((0, 0, r_tube * math.sin(psi)))
            row.append(((q.x, q.y, q.z + y_wobble * math.sin(th * 3)), (i / nu, j / nv)))
        rows.append(row)
    rows.append(rows[0])
    return builder.grid(rows, wrap_u=True, flip=False, mat=mat)

# ---------------------------------------------------------------- character build
def build_human():
    global SKIN, HAIR
    skin = make_mat("Skin", (0.80, 0.55, 0.38), rough=0.55)
    skin_dark = make_mat("SkinShadow", (0.78, 0.53, 0.38), rough=0.6)
    hair_m = make_mat("Hair", (0.16, 0.10, 0.06), rough=0.55)
    hair_light = make_mat("HairStrand", (0.30, 0.19, 0.11), rough=0.5)
    SKIN, HAIR = skin, hair_m
    tee = make_mat("TeeWhite", (0.95, 0.94, 0.90), rough=0.85)
    jacket = make_mat("JacketTeal", (0.0, 0.50, 0.52), rough=0.6)
    jacket_dark = make_mat("JacketTrim", (0.0, 0.38, 0.38), rough=0.55)
    jacket_inner = make_mat("JacketLining", (0.05, 0.30, 0.32), rough=0.8)
    jeans = make_mat("Jeans", (0.07, 0.11, 0.24), rough=0.75)
    jeans_light = make_mat("JeansLight", (0.15, 0.21, 0.40), rough=0.75)
    stitch = make_mat("StitchTan", (0.85, 0.60, 0.30), rough=0.8)
    belt_m = make_mat("Belt", (0.16, 0.10, 0.06), rough=0.5)
    gold = make_mat("Gold", (0.85, 0.62, 0.20), rough=0.25, metal=1.0)
    shoe_pink = make_mat("SneakerPink", (0.95, 0.30, 0.55), rough=0.55)
    shoe_white = make_mat("SoleWhite", (0.96, 0.95, 0.92), rough=0.6)
    bag_m = make_mat("BagLeather", (0.42, 0.26, 0.14), rough=0.6)
    bag_dark = make_mat("BagDark", (0.28, 0.17, 0.09), rough=0.6)
    eye_white = make_mat("EyeWhite", (0.98, 0.97, 0.95), rough=0.25)
    iris = make_mat("Iris", (0.25, 0.14, 0.06), rough=0.3)
    black = make_mat("Black", (0.03, 0.03, 0.03), rough=0.4)
    lips_m = make_mat("Lips", (0.75, 0.35, 0.32), rough=0.35)
    screen_m = make_mat("WatchScreen", (0.05, 0.08, 0.12), rough=0.2, emission=(0.2, 0.6, 0.9), emission_strength=0.35)

    # ---- neck (skin) ----
    b = Builder()
    loft(b, [(1.44, 0.060, 0.054, 0, 0.004), (1.52, 0.053, 0.048, 0, 0.005),
             (1.60, 0.050, 0.046, 0, 0.005), (1.68, 0.052, 0.048, 0, 0.004)], segs=32, sub=3)
    finish("Neck", b, skin)

    # ---- torso base (white tee) ----
    tee_profile = [(1.00, 0.130, 0.092, 0, 0.0), (1.06, 0.126, 0.090, 0, 0.002),
                   (1.12, 0.122, 0.088, 0, 0.004), (1.20, 0.140, 0.098, 0, 0.008),
                   (1.30, 0.150, 0.104, 0, 0.012), (1.39, 0.154, 0.103, 0, 0.006),
                   (1.46, 0.144, 0.095, 0, 0.002), (1.51, 0.103, 0.079, 0, 0.0),
                   (1.55, 0.062, 0.053, 0, 0.002)]
    b = Builder(); loft(b, tee_profile, segs=56, sub=4)
    finish("Torso_Tee", b, tee)
    # tee neckline rib
    b = Builder(); elliptical_torus(b, 1.512, 0.078, 0.064, 0, 0.004, 0.010, nu=40, nv=10)
    finish("TeeNeckline", b, make_mat("TeeRib", (0.88, 0.86, 0.82), rough=0.85))
    _stripe_m = make_mat("TeeStripe", (0.95, 0.45, 0.35), rough=0.8)
    _spts = []
    for _i in range(17):
        _th = math.pi / 2 - 1.05 + 2.1 * _i / 16
        _spts.append((math.cos(_th) * 0.156, 0.010 + math.sin(_th) * 0.108, 1.335))
    b = Builder(); tube(b, _spts, 0.0055, segs=10, sub=2)
    finish("TeeChestStripe", b, _stripe_m)
    b = Builder(); torus(b, (-0.055, 0.098, 1.250), (1, 0, 0), (0, 0, 1), (0, 1, 0), 0.014, 0.0035, nu=20, nv=8)
    finish("TeeLogo", b, _stripe_m)

    # ---- pelvis / jeans top ----
    jeans_profile = [(0.90, 0.165, 0.122, 0, 0), (0.96, 0.160, 0.119, 0, 0),
                     (1.04, 0.142, 0.106, 0, 0.002), (1.10, 0.136, 0.102, 0, 0.003),
                     (1.135, 0.138, 0.104, 0, 0.003)]
    b = Builder()
    _ps = catmull_tuple_list(jeans_profile, 4)
    _rows = []
    for (z, rx, ry, cx, cy) in _ps:
        _rows.append([((cx + math.cos(i / 56 * math.pi * 2) * rx, cy + math.sin(i / 56 * math.pi * 2) * ry, z),
                       (i / 56, z)) for i in range(56)])
    _brow = []
    for i in range(56):
        th = i / 56 * math.pi * 2
        _xn = abs(math.cos(th))
        zb = 0.815 + 0.100 * (_xn ** 2)  # centre front/back crotch low (.815), sides up on thighs (.915)
        _brow.append(((math.cos(th) * 0.148, math.sin(th) * 0.078, zb), (i / 56, 0)))
    _rows.insert(0, _brow)
    _idx = b.grid(_rows, wrap_u=True)
    for _ring, _zc in ((_idx[0], 0.890), (_idx[-1], 1.135)):
        _ci = len(b.verts); b.verts.append((0, 0, _zc)); b.uvs.append((0.5, 0.5))
        for i in range(56):
            b.tri(_ci, _ring[i], _ring[(i + 1) % 56])
    finish("JeansPelvis", b, jeans)
    # buttocks volume
    for sgn, nm in ((1, "L"), (-1, "R")):
        b = Builder(); ellipsoid(b, (sgn * 0.072, -0.075, 0.94), (0.078, 0.062, 0.095), nu=24, nv=18)
        finish(f"Buttock_{nm}", b, jeans)
        # back pocket
        b = Builder(); ellipsoid(b, (sgn * 0.070, -0.127, 0.99), (0.040, 0.013, 0.046), nu=20, nv=14)
        finish(f"BackPocket_{nm}", b, jeans_light)
    # front pocket stitch arcs + fly stitch
    for sgn in (1, -1):
        b = Builder()
        tube(b, [(sgn * 0.045, 0.117, 1.065), (sgn * 0.085, 0.111, 1.03), (sgn * 0.102, 0.088, 0.97)],
             0.004, segs=8, sub=4)
        finish("FrontPocketStitch", b, stitch)
    b = Builder(); tube(b, [(0, 0.109, 1.10), (0, 0.113, 1.02), (0, 0.108, 0.95)], 0.0035, segs=8, sub=4)
    finish("FlyStitch", b, stitch)

    # ---- belt + buckle + loops ----
    b = Builder(); elliptical_torus(b, 1.098, 0.124, 0.094, 0, 0.003, 0.015, nu=52, nv=14)  # tucks under the jacket, visible in the front opening
    finish("Belt", b, belt_m)
    b = Builder(); superellipsoid(b, (0, 0.112, 1.098), (0.026, 0.008, 0.018), exp=0.7, nu=16, nv=12)
    finish("BeltBuckle", b, gold)
    for sgn in (1, -1):
        for lx, ly in ((0.075, 0.082), (-0.075, 0.082)):
            if lx * sgn < 0: continue
            b = Builder(); superellipsoid(b, (lx, ly, 1.098), (0.011, 0.007, 0.026), exp=0.7, nu=12, nv=10)
            finish("BeltLoop", b, belt_m)

    # ---- open jacket (double-walled partial loft) ----
    jacket_profile = [(0.90, 0.163, 0.123, 0, 0), (0.96, 0.168, 0.128, 0, 0),
                      (1.04, 0.150, 0.112, 0, 0.002), (1.11, 0.140, 0.106, 0, 0.004),
                      (1.20, 0.160, 0.119, 0, 0.008), (1.32, 0.180, 0.132, 0, 0.012),
                      (1.41, 0.176, 0.124, 0, 0.004), (1.48, 0.168, 0.112, 0, 0),
                      (1.525, 0.115, 0.095, 0, 0), (1.555, 0.070, 0.062, 0, 0)]
    gap = 0.85
    th0 = math.pi / 2 + gap                 # left front edge (x- side)
    th1 = math.pi / 2 - gap + math.pi * 2   # right front edge, going the long way around the back
    b = Builder()
    samples = partial_loft_double(b, jacket_profile, th0, th1, wall=0.012, segs_theta=64, sub=4,
                                  mat_out=0, mat_in=1)
    finish("Jacket", b, [jacket, jacket_inner])
    # zipper trims along both front edges
    for th_edge in (th0, th1):
        pts = [(cx + math.cos(th_edge) * rx, cy + math.sin(th_edge) * ry, z) for (z, rx, ry, cx, cy) in samples[::3]]
        bb = Builder(); tube(bb, pts, 0.0075, segs=10, sub=1)
        finish("JacketZipperTrim", bb, jacket_dark)
    # hem band (arc tube along bottom edge)
    z0, rx0, ry0, cx0, cy0 = samples[0]
    hem_pts = [(cx0 + math.cos(th0 + (th1 - th0) * i / 24) * rx0, cy0 + math.sin(th0 + (th1 - th0) * i / 24) * ry0, z0 + 0.012)
               for i in range(25)]
    bb = Builder(); tube(bb, hem_pts, 0.011, segs=10, sub=1)
    finish("JacketHem", bb, jacket_dark)
    # collar (arc tube around neck, open at front)
    collar_pts = []
    for i in range(25):
        th = th0 + (th1 - th0) * i / 24
        collar_pts.append((math.cos(th) * 0.106, 0.002 + math.sin(th) * 0.088, 1.526))
    bb = Builder(); tube(bb, collar_pts, 0.019, segs=14, sub=2)
    finish("JacketCollar", bb, jacket)

    # ---- legs (jeans tubes) ----
    legL_pts = [(0.10, 0, 0.96), (0.105, 0.005, 0.72), (0.115, 0.010, 0.50), (0.120, 0.005, 0.30), (0.120, -0.010, 0.12)]
    legR_pts = [(-0.10, 0, 0.96), (-0.110, 0.030, 0.72), (-0.120, 0.065, 0.50), (-0.125, 0.085, 0.30), (-0.130, 0.100, 0.12)]
    leg_radii = [(0.088, 0.100), (0.078, 0.090), (0.066, 0.072), (0.060, 0.066), (0.048, 0.052)]  # (depth, width)
    for pts, nm in ((legL_pts, "L"), (legR_pts, "R")):
        b = Builder(); tube(b, pts, leg_radii, segs=28, sub=6)
        finish(f"Leg_{nm}", b, jeans)
        # folded cuff
        ankle = pts[-1]
        b = Builder(); tube(b, [(ankle[0], ankle[1], 0.185), (ankle[0], ankle[1], 0.125)],
                            [(0.056, 0.060), (0.054, 0.058)], segs=28, sub=3)
        finish(f"JeansCuff_{nm}", b, jeans_light)
        # outer seam stitch
        sgn = 1 if nm == "L" else -1
        seam_pts = [(p[0] + sgn * w, p[1], p[2]) for p, (d, w) in zip(pts, leg_radii)]
        b = Builder(); tube(b, seam_pts, 0.0035, segs=8, sub=5)
        finish(f"LegSeam_{nm}", b, stitch)

    # ---- shoes ----
    for ankle, yaw_deg, nm in (((0.120, -0.010, 0), 6, "L"), ((-0.130, 0.100, 0), -5, "R")):
        make_shoe(ankle, yaw_deg, nm, shoe_pink, shoe_white, tee)

    # ---- arms: jacket sleeves + hands ----
    # left arm (x+) hangs down
    armL = [(0.205, 0, 1.455), (0.270, 0.015, 1.30), (0.305, 0.030, 1.175), (0.325, 0.050, 1.05), (0.335, 0.065, 0.955)]
    armR = [(-0.205, 0, 1.455), (-0.270, 0.020, 1.30), (-0.315, 0.055, 1.17), (-0.260, 0.095, 1.10), (-0.200, 0.115, 1.045)]
    sleeve_radii = [0.066, 0.057, 0.048, 0.041, 0.035]
    for pts, nm in ((armL, "L"), (armR, "R")):
        b = Builder(); ellipsoid(b, pts[0], (0.064, 0.068, 0.074), nu=24, nv=18)
        finish(f"Deltoid_{nm}", b, jacket)
        b = Builder(); tube(b, pts, sleeve_radii, segs=28, sub=6)
        finish(f"Sleeve_{nm}", b, jacket)
        # cuff
        b = Builder(); tube(b, [pts[3], pts[4]], [sleeve_radii[3] + 0.005, sleeve_radii[4] + 0.005], segs=28, sub=3)
        finish(f"Cuff_{nm}", b, jacket_dark)
        # shoulder seam ring
        mid = tuple((pts[0][k] + pts[1][k]) / 2 for k in range(3))
        tang = tuple(pts[1][k] - pts[0][k] for k in range(3))
        b = Builder(); ring_around(b, mid, tang, 0.060, 0.006, nu=28, nv=10)
        finish(f"ShoulderSeam_{nm}", b, jacket_dark)
    # right hand -> jacket pocket (patch + trim + thumb hint)
    b = Builder(); superellipsoid(b, (-0.142, 0.108, 1.025), (0.052, 0.016, 0.066), euler=(0, 0, -18), exp=0.7, nu=20, nv=14)
    finish("PocketPatch_R", b, jacket_dark)
    b = Builder(); tube(b, [(-0.182, 0.118, 1.072), (-0.140, 0.128, 1.058), (-0.098, 0.128, 1.043)], 0.008, segs=10, sub=3)
    finish("PocketTrim_R", b, jacket)
    b = Builder(); ellipsoid(b, (-0.185, 0.128, 1.035), (0.016, 0.020, 0.034), euler=(0, 0, 25), nu=16, nv=12)
    finish("Thumb_R", b, skin)
    # left wrist skin + hand + fingers + thumb
    b = Builder(); tube(b, [(0.335, 0.065, 0.960), (0.335, 0.070, 0.905)], [0.032, 0.026], segs=20, sub=3)
    finish("Wrist_L", b, skin)
    b = Builder(); ellipsoid(b, (0.335, 0.070, 0.870), (0.021, 0.043, 0.070), nu=20, nv=16)
    finish("Hand_L_Palm", b, skin)
    finger_len = [0.058, 0.072, 0.066, 0.052]
    for fi, (dy, fl) in enumerate(zip((-0.028, -0.010, 0.008, 0.026), finger_len)):
        y0 = 0.070 + dy
        b = Builder()
        tube(b, [(0.335, y0, 0.818), (0.329, y0 + 0.002, 0.818 - fl * 0.55), (0.322, y0 + 0.005, 0.818 - fl)],
             [0.0105, 0.0095, 0.008], segs=14, sub=4)
        finish(f"Finger_L_{fi}", b, skin)
    b = Builder()
    tube(b, [(0.322, 0.104, 0.858), (0.313, 0.132, 0.812), (0.317, 0.139, 0.768)],
         [0.013, 0.0115, 0.0095], segs=14, sub=4)
    finish("Thumb_L", b, skin)
    # smartwatch on left wrist
    b = Builder(); tube(b, [(0.327, 0.056, 1.005), (0.334, 0.064, 0.960)], [0.045, 0.042], segs=24, sub=2)
    finish("WatchBand", b, black)
    b = Builder(); superellipsoid(b, (0.370, 0.062, 0.982), (0.009, 0.020, 0.024), exp=0.75, nu=16, nv=12)
    finish("WatchFace", b, screen_m)

    # ---- messenger bag + strap ----
    strap_pts = [(0.175, 0.020, 1.475), (0.120, 0.105, 1.380), (0.020, 0.135, 1.260), (-0.110, 0.110, 1.140), (-0.190, 0.060, 1.030), (-0.218, 0.030, 0.985)]
    b = Builder(); tube(b, strap_pts, 0.016, segs=14, sub=6)
    finish("BagStrap", b, bag_dark)
    b = Builder(); superellipsoid(b, (-0.228, 0.028, 0.905), (0.056, 0.036, 0.086), exp=0.66, nu=22, nv=16)
    finish("BagBody", b, bag_m)
    b = Builder(); superellipsoid(b, (-0.228, 0.058, 0.928), (0.058, 0.020, 0.052), euler=(-8, 0, 0), exp=0.66, nu=20, nv=14)
    finish("BagFlap", b, bag_dark)
    b = Builder(); superellipsoid(b, (-0.228, 0.080, 0.905), (0.018, 0.006, 0.012), exp=0.7, nu=12, nv=10)
    finish("BagBuckle", b, gold)

    # ---- necklace + pendant + earrings ----
    neck_pts = []
    for i in range(13):
        th = math.pi / 2 - 1.0 + 2.0 * i / 12
        neck_pts.append((math.cos(th) * 0.082, 0.006 + math.sin(th) * 0.076, 1.500 - 0.028 * math.sin(th)))
    b = Builder(); tube(b, neck_pts, 0.0035, segs=8, sub=3)
    finish("Necklace", b, gold)
    b = Builder(); ellipsoid(b, (0, 0.084, 1.465), (0.013, 0.007, 0.017), nu=14, nv=10)
    finish("Pendant", b, gold)

    build_head(skin, hair_m, hair_light, eye_white, iris, black, lips_m, gold)

# ---------------------------------------------------------------- shoes
def make_shoe(ankle, yaw_deg, nm, mat_upper, mat_sole, mat_lace):
    ax, ay = ankle[0], ankle[1]
    m = rot_matrix((0, 0, yaw_deg))
    def place(builder, start):
        for i in range(start, len(builder.verts)):
            p = m @ Vector(builder.verts[i])
            builder.verts[i] = (p.x + ax, p.y + ay, p.z)
    # upper: lofted sections along +Y (local), heel at y=-0.05, toe at y=0.30
    sections = [  # (y, half_width, height)
        (-0.050, 0.034, 0.062), (-0.020, 0.050, 0.082), (0.030, 0.056, 0.088),
        (0.080, 0.057, 0.078), (0.140, 0.055, 0.062), (0.200, 0.052, 0.050),
        (0.250, 0.046, 0.038), (0.285, 0.034, 0.026), (0.305, 0.016, 0.016),
    ]
    samples = catmull_tuple_list(sections, 3)
    b = Builder(); start = 0
    rows = []
    across = 20
    for (yy, w, h) in samples:
        row = []
        for i in range(across + 1):
            s = i / across
            x = (s - 0.5) * 2 * w
            z = 0.030 + h * (math.sin(math.pi * s) ** 0.85)
            row.append(((x, yy, z), (s, yy * 3)))
        rows.append(row)
    idx = b.grid(rows, wrap_u=False, flip=False)
    # heel cap + toe cap fans
    for end_j, flip in ((0, True), (len(rows) - 1, False)):
        yy, w, h = samples[end_j]
        cidx = len(b.verts); b.verts.append((0, yy, 0.030 + h * 0.45)); b.uvs.append((0.5, 0.5))
        ring = idx[end_j]
        for i in range(across):
            if flip: b.tri(cidx, ring[i + 1], ring[i])
            else: b.tri(cidx, ring[i], ring[i + 1])
    place(b, start)
    finish(f"Shoe_{nm}", b, mat_upper)
    # sole (flattened elongated ellipsoid) + pink stripe
    b = Builder(); start = len(b.verts)
    ellipsoid(b, (0, 0.125, 0.019), (0.063, 0.172, 0.019), nu=28, nv=16)
    place(b, start)
    finish(f"Sole_{nm}", b, mat_sole)
    b = Builder(); start = 0
    ellipsoid(b, (0, 0.125, 0.011), (0.065, 0.174, 0.008), nu=28, nv=12)
    place(b, start)
    finish(f"SoleStripe_{nm}", b, shoe_pink_global())
    # tongue + laces
    b = Builder(); start = 0
    ellipsoid(b, (0, 0.085, 0.108), (0.034, 0.045, 0.014), euler=(-32, 0, 0), nu=18, nv=12)
    place(b, start)
    finish(f"Tongue_{nm}", b, mat_sole)
    for li, ly in enumerate((0.075, 0.105, 0.135, 0.165)):
        # height approx from section profile
        hh = {0.075: 0.118, 0.105: 0.110, 0.135: 0.102, 0.165: 0.094}[ly]
        b = Builder(); start = 0
        tube(b, [(-0.032, ly, hh), (0.032, ly, hh)], 0.0068, segs=10, sub=1)
        place(b, start)
        finish(f"Lace_{nm}_{li}", b, mat_lace)

def shoe_pink_global():
    return make_mat("SneakerPink", (0.95, 0.30, 0.55), rough=0.55)

# ---------------------------------------------------------------- head & hair
def build_head(skin, hair_m, hair_light, eye_white, iris, black, lips_m, gold):
    HC = Vector((0, 0.002, 1.630))     # head centre
    RX, RY, RZ = 0.104, 0.112, 0.130

    def head_point(u, v):
        phi = v * math.pi
        th = u * math.pi * 2
        sp, cp = math.sin(phi), math.cos(phi)
        x = RX * sp * math.cos(th)
        y = RY * sp * math.sin(th)
        z = RZ * cp
        # jaw taper + chin tuck
        taper = 1.0 - 0.20 * smoothstep(2.15, 2.95, phi)
        x *= taper; y *= taper
        y -= 0.012 * smoothstep(2.35, 3.05, phi)
        # cheekbones
        cheek = 1.0 + 0.035 * math.exp(-(((phi - 2.0) / 0.35) ** 2)) * abs(math.cos(th))
        x *= cheek; y *= cheek
        # flatten the face (front = +Y)
        if y > 0.02:
            y = 0.02 + (y - 0.02) * 0.84
        return (HC.x + x, HC.y + y, HC.z + z)

    b = Builder()
    grid_param(b, 56, 30, head_point, wrap_u=True)
    finish("Head", b, skin)

    # nose: bridge + tip + base
    b = Builder(); ellipsoid(b, (0, 0.090, HC.z - 0.008), (0.014, 0.018, 0.026), euler=(18, 0, 0), nu=20, nv=14)
    finish("NoseBridge", b, skin)
    b = Builder(); ellipsoid(b, (0, 0.104, HC.z - 0.023), (0.0135, 0.013, 0.0135), nu=18, nv=12)
    finish("NoseTip", b, skin)
    b = Builder(); ellipsoid(b, (0, 0.084, HC.z - 0.042), (0.024, 0.013, 0.013), nu=18, nv=12)
    finish("NoseBase", b, skin)

    # ears + earrings
    for sgn, nm in ((1, "L"), (-1, "R")):
        b = Builder(); ellipsoid(b, (sgn * 0.100, HC.y - 0.004, HC.z + 0.002),
                                  (0.013, 0.030, 0.042), nu=18, nv=14)
        finish(f"Ear_{nm}", b, skin)
        b = Builder()
        torus(b, (sgn * 0.102, HC.y - 0.004, HC.z - 0.048), (0, 1, 0), (0, 0, 1), (1, 0, 0), 0.016, 0.0032, nu=20, nv=8)
        finish(f"Earring_{nm}", b, gold)

    # eyes, brows, lashes, lips
    for sgn, nm in ((1, "L"), (-1, "R")):
        ex, ez = sgn * 0.037, HC.z + 0.016
        b = Builder(); ellipsoid(b, (ex, 0.084, ez), (0.017, 0.0085, 0.0145), nu=18, nv=12)
        finish(f"Eye_{nm}", b, eye_white)
        b = Builder(); ellipsoid(b, (ex, 0.090, ez), (0.009, 0.0035, 0.009), nu=14, nv=10)
        finish(f"Iris_{nm}", b, iris)
        b = Builder(); ellipsoid(b, (ex, 0.093, ez), (0.0042, 0.002, 0.0042), nu=12, nv=8)
        finish(f"Pupil_{nm}", b, black)
        # brow arc
        brow_pts = [(sgn * 0.014, 0.086, ez + 0.036), (sgn * 0.032, 0.090, ez + 0.046),
                    (sgn * 0.051, 0.088, ez + 0.044), (sgn * 0.066, 0.081, ez + 0.034)]
        b = Builder(); tube(b, brow_pts, 0.0052, segs=10, sub=4)
        finish(f"Brow_{nm}", b, hair_m)
        # upper lash line
        lash_pts = [(ex - sgn * 0.015, 0.090, ez + 0.006), (ex, 0.094, ez + 0.012), (ex + sgn * 0.015, 0.090, ez + 0.006)]
        b = Builder(); tube(b, lash_pts, 0.0022, segs=8, sub=4)
        finish(f"Lash_{nm}", b, black)
    b = Builder(); ellipsoid(b, (0, 0.080, HC.z - 0.068), (0.030, 0.009, 0.008), nu=18, nv=12)
    finish("Lips", b, lips_m)

    # ---- hair cap (double-walled partial sphere) ----
    HRX, HRY, HRZ = RX + 0.009, RY + 0.009, RZ + 0.009
    HCC = Vector((0, HC.y - 0.006, HC.z + 0.007))
    def phi_max(th):
        s = math.sin(th)
        base = math.pi * (0.60 - 0.30 * (max(s, 0.0) ** 1.5) + 0.22 * max(-s, 0.0))
        return base + 0.02 * math.sin(th * 7)
    def hair_point(scale):
        def f(u, v):
            th = u * math.pi * 2
            phi = v * phi_max(th)
            p = Vector((HRX * scale * math.sin(phi) * math.cos(th),
                        HRY * scale * math.sin(phi) * math.sin(th),
                        HRZ * scale * math.cos(phi)))
            return (HCC.x + p.x, HCC.y + p.y, HCC.z + p.z)
        return f
    b = Builder()
    nu_h, nv_h = 56, 22
    idx_o = grid_param(b, nu_h, nv_h, hair_point(1.0), wrap_u=True, flip=False)
    idx_i = grid_param(b, nu_h, nv_h, hair_point(0.93), wrap_u=True, flip=True)
    # stitch the bottom boundary ring
    for i in range(nu_h):
        i2 = (i + 1) % nu_h
        b.quad(idx_o[nv_h][i], idx_o[nv_h][i2], idx_i[nv_h][i2], idx_i[nv_h][i])
    finish("HairCap", b, hair_m)

    # back hair panel + side locks
    b = Builder(); ellipsoid(b, (0, -0.095, 1.485), (0.125, 0.045, 0.200), nu=28, nv=20)
    finish("HairBack", b, hair_m)
    for sgn, nm in ((1, "L"), (-1, "R")):
        b = Builder(); ellipsoid(b, (sgn * 0.108, -0.055, 1.530), (0.026, 0.038, 0.140), nu=20, nv=16)
        finish(f"HairLock_{nm}", b, hair_m)
    # back strands
    for si in range(11):
        spread = -0.85 + si * (1.7 / 10)
        phi_s = 0.95
        _dir = Vector((math.sin(phi_s) * math.sin(spread), -math.sin(phi_s) * math.cos(spread), math.cos(phi_s)))
        _start = HCC + Vector((_dir.x * (HRX + 0.004), _dir.y * (HRY + 0.004), _dir.z * (HRZ + 0.004)))
        x0 = _start.x
        zend = 1.36 + (0.05 if si % 3 == 0 else 0.0) + (0.03 if si % 4 == 0 else 0.0)
        b = Builder()
        tube(b, [tuple(_start), (x0 * 1.15, -0.138, 1.58), (x0 * 1.22 + (0.006 if si % 2 else -0.006), -0.142, zend)],
             [0.0055, 0.0052, 0.0042], segs=8, sub=5)
        finish(f"HairStrand_{si}", b, hair_light)

# ---------------------------------------------------------------- main
def clear_scene():
    for obj in list(bpy.data.objects):
        bpy.data.objects.remove(obj, do_unlink=True)
    for m in list(bpy.data.materials):
        bpy.data.materials.remove(m)

def main():
    global COLLECTION
    clear_scene()
    MATS.clear()
    COLLECTION = bpy.data.collections.new("Human")
    bpy.context.scene.collection.children.link(COLLECTION)
    build_human()

    # stats
    tris = 0
    for o in COLLECTION.objects:
        tris += sum(len(p.vertices) - 2 for p in o.data.polygons)
    print(f"[human] objects={len(COLLECTION.objects)} triangles={tris}")

    bpy.ops.export_scene.gltf(filepath=GLB_PATH, export_format='GLB', export_yup=True)
    print("[human] exported:", GLB_PATH, os.path.getsize(GLB_PATH) // 1024, "KB")
    bpy.ops.wm.save_as_mainfile(filepath=BLEND_PATH)
    print("[human] saved:", BLEND_PATH, os.path.getsize(BLEND_PATH) // 1024, "KB")

    render_previews()

def look_at(obj, point):
    d = Vector(point) - obj.location
    obj.rotation_euler = d.to_track_quat('-Z', 'Y').to_euler()

def render_previews():
    scene = bpy.context.scene
    # world
    world = bpy.data.worlds.new("World") if not scene.world else scene.world
    scene.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes["Background"]
    bg.inputs[0].default_value = (0.10, 0.06, 0.16, 1.0)
    bg.inputs[1].default_value = 0.7
    # ground disc
    bpy.ops.mesh.primitive_circle_add(vertices=48, radius=4.0, fill_type='NGON', location=(0, 0, 0))
    ground = bpy.context.active_object
    ground.name = "GroundDisc"
    gm = bpy.data.materials.new("Ground")
    gm.use_nodes = True
    gm.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.16, 0.10, 0.22, 1.0)
    gm.node_tree.nodes["Principled BSDF"].inputs["Roughness"].default_value = 0.6
    ground.data.materials.append(gm)
    # lights
    sun_data = bpy.data.lights.new("Sun", 'SUN')
    sun_data.energy = 3.0; sun_data.color = (1.0, 0.72, 0.5); sun_data.angle = 0.25
    sun = bpy.data.objects.new("Sun", sun_data)
    scene.collection.objects.link(sun)
    sun.rotation_euler = (math.radians(52), 0, math.radians(-38))
    key_data = bpy.data.lights.new("Key", 'AREA')
    key_data.energy = 500; key_data.size = 2.0; key_data.color = (1.0, 0.85, 0.7)
    key = bpy.data.objects.new("Key", key_data)
    scene.collection.objects.link(key)
    key.location = (1.8, 2.6, 2.6); look_at(key, (0, 0, 1.0))
    rim_data = bpy.data.lights.new("RimPink", 'AREA')
    rim_data.energy = 700; rim_data.size = 1.5; rim_data.color = (1.0, 0.3, 0.6)
    rim = bpy.data.objects.new("RimPink", rim_data)
    scene.collection.objects.link(rim)
    rim.location = (-2.2, -2.0, 2.2); look_at(rim, (0, 0, 1.2))
    # camera
    cam_data = bpy.data.cameras.new("Camera")
    cam_data.lens = 52
    cam = bpy.data.objects.new("Camera", cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam
    # render settings
    scene.render.engine = 'CYCLES'
    scene.cycles.device = 'CPU'
    scene.cycles.samples = 40
    scene.cycles.use_denoising = True
    scene.render.resolution_x = 720
    scene.render.resolution_y = 960
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = 'PNG'
    views = [
        ("preview_front.png", (0.0, 3.05, 1.02), (0, 0, 0.94)),
        ("preview_3q.png", (1.65, 2.35, 1.32), (0, 0, 0.94)),
    ]
    for fname, loc, tgt in views:
        cam.location = loc
        look_at(cam, tgt)
        scene.render.filepath = os.path.join(OUT_DIR, fname)
        print("[human] rendering", fname, "...", flush=True)
        bpy.ops.render.render(write_still=True)
        print("[human] done:", scene.render.filepath, flush=True)

if __name__ == "__main__":
    main()
