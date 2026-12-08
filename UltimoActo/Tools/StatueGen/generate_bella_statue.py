"""
Pipeline reproducible (Ruta B - Blender Headless) para generar:
1. Modelo 3D de alta calidad Statue_Bella (época 1929) con LOD0 (~35k-65k tris), LOD1 y LOD2.
2. Materiales PBR de mármol blanco-marfil pulido con vetas grises finas, oro envejecido y placa de latón "Academia Vesper".
3. Exportación a .glb / .fbx en Assets/_Project/Art/Statues/.
4. Renders de verificación (Frente, 3/4, Perfil, Espalda, Primer plano Cara y Tutú) para revisión.
"""

import bpy
import bmesh
import math
import os
from mathutils import Vector, Euler, Matrix

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
PROJECT_ROOT = os.path.abspath(os.path.join(SCRIPT_DIR, "..", ".."))
OUT_ART_DIR = os.path.join(PROJECT_ROOT, "Assets", "_Project", "Art", "Statues")
RENDER_DIR = os.path.join(SCRIPT_DIR, "renders_bella")
os.makedirs(OUT_ART_DIR, exist_ok=True)
os.makedirs(RENDER_DIR, exist_ok=True)


def clear_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def create_collection(name, parent=None):
    col = bpy.data.collections.new(name)
    if parent is None:
        bpy.context.scene.collection.children.link(col)
    else:
        parent.children.link(col)
    return col


def link_to_collection(obj, col):
    for c in list(obj.users_collection):
        c.objects.unlink(obj)
    col.objects.link(obj)


# ==============================================================================
# MATERIALES PBR PROCEDURALES (MÁRMOL PULIDO, ORO ENVEJECIDO, LATÓN)
# ==============================================================================

def create_bella_materials():
    # 1. Mármol blanco-marfil pulido con vetas grises finas y sutil subsurface
    mat_marble = bpy.data.materials.new("Mat_Bella_Marble_1929")
    mat_marble.use_nodes = True
    nt = mat_marble.node_tree
    nt.nodes.clear()

    out = nt.nodes.new("ShaderNodeOutputMaterial")
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.inputs["Roughness"].default_value = 0.22
    bsdf.inputs["IOR"].default_value = 1.50
    if "Subsurface Weight" in bsdf.inputs:
        bsdf.inputs["Subsurface Weight"].default_value = 0.14
        bsdf.inputs["Subsurface Scale"].default_value = 0.018

    tex_coord = nt.nodes.new("ShaderNodeTexCoord")
    mapping = nt.nodes.new("ShaderNodeMapping")
    mapping.inputs["Scale"].default_value = (3.4, 3.4, 3.4)

    noise_warp = nt.nodes.new("ShaderNodeTexNoise")
    noise_warp.inputs["Scale"].default_value = 3.8
    noise_warp.inputs["Detail"].default_value = 8.0
    noise_warp.inputs["Roughness"].default_value = 0.65

    mix_vec = nt.nodes.new("ShaderNodeMix")
    mix_vec.data_type = 'VECTOR'
    mix_vec.inputs["Factor"].default_value = 0.22

    wave = nt.nodes.new("ShaderNodeTexWave")
    wave.wave_type = 'BANDS'
    wave.bands_direction = 'DIAGONAL'
    wave.wave_profile = 'SIN'
    wave.inputs["Scale"].default_value = 4.2
    wave.inputs["Distortion"].default_value = 10.5
    wave.inputs["Detail"].default_value = 8.0
    wave.inputs["Detail Scale"].default_value = 2.4

    ramp = nt.nodes.new("ShaderNodeValToRGB")
    ramp.color_ramp.elements[0].position = 0.04
    ramp.color_ramp.elements[0].color = (0.68, 0.65, 0.60, 1.0)  # Veta gris cálida muy fina
    e_mid = ramp.color_ramp.elements.new(0.14)
    e_mid.color = (0.90, 0.87, 0.82, 1.0)
    ramp.color_ramp.elements[2].position = 0.35
    ramp.color_ramp.elements[2].color = (0.96, 0.93, 0.88, 1.0)  # Mármol blanco-marfil pulido

    # Micro variación de rugosidad y bump sutil
    bump = nt.nodes.new("ShaderNodeBump")
    bump.inputs["Strength"].default_value = 0.035
    bump.inputs["Distance"].default_value = 0.003

    rough_ramp = nt.nodes.new("ShaderNodeValToRGB")
    rough_ramp.color_ramp.elements[0].position = 0.05
    rough_ramp.color_ramp.elements[0].color = (0.25, 0.25, 0.25, 1.0)
    rough_ramp.color_ramp.elements[1].position = 0.50
    rough_ramp.color_ramp.elements[1].color = (0.16, 0.16, 0.16, 1.0)

    nt.links.new(tex_coord.outputs["Object"], mapping.inputs["Vector"])
    nt.links.new(mapping.outputs["Vector"], noise_warp.inputs["Vector"])
    nt.links.new(mapping.outputs["Vector"], mix_vec.inputs["A"])
    nt.links.new(noise_warp.outputs["Color"], mix_vec.inputs["B"])
    nt.links.new(mix_vec.outputs["Result"], wave.inputs["Vector"])
    nt.links.new(wave.outputs["Fac"], ramp.inputs["Fac"])
    nt.links.new(wave.outputs["Fac"], rough_ramp.inputs["Fac"])
    nt.links.new(noise_warp.outputs["Fac"], bump.inputs["Height"])
    nt.links.new(ramp.outputs["Color"], bsdf.inputs["Base Color"])
    nt.links.new(rough_ramp.outputs["Color"], bsdf.inputs["Roughness"])
    nt.links.new(bump.outputs["Normal"], bsdf.inputs["Normal"])
    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])

    # 2. Oro envejecido (tiara y ribete del corpiño)
    mat_gold = bpy.data.materials.new("Mat_Bella_AgedGold")
    mat_gold.use_nodes = True
    nt_g = mat_gold.node_tree
    bsdf_g = nt_g.nodes.get("Principled BSDF")
    bsdf_g.inputs["Base Color"].default_value = (0.78, 0.61, 0.25, 1.0)
    bsdf_g.inputs["Metallic"].default_value = 0.92
    bsdf_g.inputs["Roughness"].default_value = 0.28

    # 3. Latón satinado para la placa frontal
    mat_brass = bpy.data.materials.new("Mat_Bella_BrassPlaque")
    mat_brass.use_nodes = True
    nt_b = mat_brass.node_tree
    bsdf_b = nt_b.nodes.get("Principled BSDF")
    bsdf_b.inputs["Base Color"].default_value = (0.64, 0.49, 0.20, 1.0)
    bsdf_b.inputs["Metallic"].default_value = 0.88
    bsdf_b.inputs["Roughness"].default_value = 0.36

    # 4. Texto grabado oscuro sobre la placa
    mat_engraved = bpy.data.materials.new("Mat_Bella_EngravedText")
    mat_engraved.use_nodes = True
    bsdf_e = mat_engraved.node_tree.nodes.get("Principled BSDF")
    bsdf_e.inputs["Base Color"].default_value = (0.14, 0.10, 0.05, 1.0)
    bsdf_e.inputs["Metallic"].default_value = 0.45
    bsdf_e.inputs["Roughness"].default_value = 0.55

    return mat_marble, mat_gold, mat_brass, mat_engraved


# ==============================================================================
# UTILIDADES DE ESCULPIDO DE MALLA ORGÁNICA (LOFTING + SUBSURF)
# ==============================================================================

def add_loft_to_bmesh(bm, rings, segs=24, cap_start=True, cap_end=True):
    """
    rings: lista de (center_vec3, rx, rz, axis_forward_hint, rot_euler_or_None)
    o simplemente lista de anillos de vértices precomputados list[list[Vector]].
    """
    ring_verts = []
    for pts in rings:
        vlist = [bm.verts.new(p) for p in pts]
        ring_verts.append(vlist)

    n_rings = len(ring_verts)
    n_pts = len(ring_verts[0])
    for r in range(n_rings - 1):
        r0 = ring_verts[r]
        r1 = ring_verts[r + 1]
        for i in range(n_pts):
            ni = (i + 1) % n_pts
            try:
                bm.faces.new((r0[i], r0[ni], r1[ni], r1[i]))
            except ValueError:
                pass

    if cap_start and n_pts >= 3:
        try:
            bm.faces.new(list(reversed(ring_verts[0])))
        except ValueError:
            pass
    if cap_end and n_pts >= 3:
        try:
            bm.faces.new(ring_verts[-1])
        except ValueError:
            pass


def make_ellipse_ring(center, rx, ry, segs=24, tilt_x=0.0, tilt_z=0.0, mod_fn=None):
    pts = []
    rot = Euler((tilt_x, 0.0, tilt_z), 'XYZ').to_matrix()
    for i in range(segs):
        ang = (i / segs) * math.tau
        ca = math.cos(ang)
        sa = math.sin(ang)
        lx = ca * rx
        ly = sa * ry
        if mod_fn is not None:
            lx, ly, dz = mod_fn(ang, ca, sa, lx, ly)
        else:
            dz = 0.0
        v = Vector((lx, ly, dz)) @ rot.transposed() + center
        pts.append(v)
    return pts


def make_tube_rings(points, radii, segs=16, squish_y=1.0):
    """Genera anillos orientados a lo largo de una curva 3D."""
    rings = []
    n = len(points)
    prev_normal = None
    for idx in range(n):
        p = points[idx]
        if idx == 0:
            tangent = (points[1] - points[0]).normalized()
        elif idx == n - 1:
            tangent = (points[n - 1] - points[n - 2]).normalized()
        else:
            tangent = (points[idx + 1] - points[idx - 1]).normalized()

        if prev_normal is None:
            ref = Vector((0.0, 1.0, 0.0)) if abs(tangent.y) < 0.92 else Vector((1.0, 0.0, 0.0))
            binorm = tangent.cross(ref).normalized()
        else:
            binorm = tangent.cross(prev_normal).normalized()
            if binorm.length < 1e-4:
                binorm = Vector((1.0, 0.0, 0.0))
        norm = binorm.cross(tangent).normalized()
        prev_normal = norm

        rad = radii[idx]
        pts = []
        for s in range(segs):
            ang = (s / segs) * math.tau
            offset = binorm * (math.cos(ang) * rad) + norm * (math.sin(ang) * rad * squish_y)
            pts.append(p + offset)
        rings.append(pts)
    return rings


def build_mesh_obj(name, bm, mat, col, subsurf_levels=2, smooth=True):
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    mesh = bpy.data.meshes.new(name + "_Mesh")
    bm.to_mesh(mesh)
    bm.free()

    obj = bpy.data.objects.new(name, mesh)
    link_to_collection(obj, col)
    if mat is not None:
        obj.data.materials.append(mat)

    if smooth:
        for poly in obj.data.polygons:
            poly.use_smooth = True

    if subsurf_levels > 0:
        sub = obj.modifiers.new("Subsurf", 'SUBSURF')
        sub.levels = subsurf_levels
        sub.render_levels = subsurf_levels

    return obj


# ==============================================================================
# 1. PEDESTAL NEOCLÁSICO PARAMÉTRICO (VOLUTAS, ACANTO, PLACA "ACADEMIA VESPER")
# ==============================================================================

def build_neoclassical_pedestal(col, mat_marble, mat_brass, mat_engraved):
    """
    Pedestal neoclásico de mármol (Y: 0.00 a 0.71 m) fiel al concept:
    - Basamento arquitectónico escalonado con biseles nítidos
    - 4 pilastras de esquina con volutas en espiral enrollada
    - Paneles laterales con hojas de acanto talladas en relieve
    - Placa frontal de latón con texto "Academia Vesper"
    """
    objs = []

    # 1. Cuerpo arquitectónico escalonado con perfil cuadrado biselado
    bm = bmesh.new()
    # (z, half_width)
    tiers = [
        (0.00, 0.39), (0.06, 0.39),
        (0.06, 0.35), (0.11, 0.35),
        (0.11, 0.31), (0.14, 0.27),
        (0.14, 0.265), (0.51, 0.265),
        (0.51, 0.29), (0.55, 0.33),
        (0.55, 0.36), (0.62, 0.36),
        (0.62, 0.33), (0.67, 0.33),
    ]
    rings = []
    for z, hw in tiers:
        rings.append([
            Vector((-hw, -hw, z)),
            Vector(( hw, -hw, z)),
            Vector(( hw,  hw, z)),
            Vector((-hw,  hw, z)),
        ])
    add_loft_to_bmesh(bm, rings, segs=4, cap_start=True, cap_end=True)
    ped_body = build_mesh_obj("Pedestal_MarbleBody", bm, mat_marble, col, smooth=False, subsurf_levels=0)
    bev_ped = ped_body.modifiers.new("Bevel", 'BEVEL')
    bev_ped.width = 0.007
    bev_ped.segments = 2
    bev_ped.limit_method = 'ANGLE'
    bev_ped.angle_limit = math.radians(28.0)
    for p in ped_body.data.polygons:
        p.use_smooth = True
    objs.append(ped_body)

    # Plinto circular superior donde apoya la bailarina (0.67 a 0.71 m)
    bpy.ops.mesh.primitive_cylinder_add(vertices=32, radius=0.22, depth=0.04, location=(0.0, 0.0, 0.69))
    plinth = bpy.context.active_object
    plinth.name = "Pedestal_TopPlinth"
    bev_pl = plinth.modifiers.new("Bevel", 'BEVEL')
    bev_pl.width = 0.006
    bev_pl.segments = 2
    for p in plinth.data.polygons:
        p.use_smooth = True
    plinth.data.materials.append(mat_marble)
    link_to_collection(plinth, col)
    objs.append(plinth)

    # 2. Cuatro pilastras de esquina con volutas jónicas en espiral
    bm_scroll = bmesh.new()
    corner_angles = [math.pi * 0.25, math.pi * 0.75, math.pi * 1.25, math.pi * 1.75]
    for c_ang in corner_angles:
        dir_xy = Vector((math.cos(c_ang), math.sin(c_ang), 0.0))
        tan_xy = Vector((-dir_xy.y, dir_xy.x, 0.0))
        base_r = 0.355
        # Pilastra vertical acanalada en la esquina
        p_pts = [
            Vector((dir_xy.x * base_r, dir_xy.y * base_r, 0.14)),
            Vector((dir_xy.x * (base_r - 0.015), dir_xy.y * (base_r - 0.015), 0.24)),
            Vector((dir_xy.x * (base_r - 0.015), dir_xy.y * (base_r - 0.015), 0.43)),
            Vector((dir_xy.x * base_r, dir_xy.y * base_r, 0.52)),
        ]
        add_loft_to_bmesh(bm_scroll, make_tube_rings(p_pts, [0.036, 0.028, 0.028, 0.036], segs=12))

        # Voluta superior en espiral enrollada hacia afuera
        for end_z, sign_z in ((0.50, 1.0), (0.16, -1.0)):
            sp_pts = []
            sp_rads = []
            for k in range(18):
                t = k / 17.0
                theta = t * math.tau * 1.35
                spiral_r = 0.042 * (1.0 - 0.72 * t)
                out_offset = base_r + 0.015 + math.cos(theta) * spiral_r
                z_off = end_z + sign_z * (0.012 + math.sin(theta) * spiral_r)
                sp_pts.append(Vector((dir_xy.x * out_offset, dir_xy.y * out_offset, z_off)))
                sp_rads.append(0.018 * (1.0 - 0.45 * t))
            add_loft_to_bmesh(bm_scroll, make_tube_rings(sp_pts, sp_rads, segs=10))

    ped_scrolls = build_mesh_obj("Pedestal_CornerVolutes", bm_scroll, mat_marble, col, subsurf_levels=1)
    objs.append(ped_scrolls)

    # 3. Paneles laterales con hojas de acanto en relieve (izquierdo, derecho y trasero)
    bm_acanthus = bmesh.new()
    panel_dirs = [
        math.pi * 0.5,
        -math.pi * 0.5,
        math.pi,
    ]
    for yaw in panel_dirs:
        rot_m = Euler((0.0, 0.0, yaw), 'XYZ').to_matrix()
        # Marco del panel lateral
        for leaf_i in range(-2, 3):
            tilt = leaf_i * 0.36
            pts = []
            rads = []
            for k in range(10):
                t = k / 9.0
                lx = math.sin(tilt) * t * 0.145
                lz = 0.19 + math.cos(tilt) * t * 0.23
                ly = -0.266 - math.sin(t * math.pi) * 0.022
                v_local = Vector((lx, ly, lz)) @ rot_m.transposed()
                pts.append(v_local)
                rads.append(0.024 * (1.0 - 0.55 * t) * (0.65 + 0.35 * math.sin(t * math.pi)))
            add_loft_to_bmesh(bm_acanthus, make_tube_rings(pts, rads, segs=8), segs=8)
    ped_acanthus = build_mesh_obj("Pedestal_AcanthusRelief", bm_acanthus, mat_marble, col, subsurf_levels=1)
    objs.append(ped_acanthus)

    # 4. Placa frontal de latón (-Y es frente en Blender antes de exportar a Unity)
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, -0.268, 0.335))
    plaque = bpy.context.active_object
    plaque.name = "Pedestal_BrassPlaque"
    plaque.scale = (0.30, 0.018, 0.16)
    bpy.ops.object.transform_apply(scale=True)
    bev = plaque.modifiers.new("Bevel", 'BEVEL')
    bev.width = 0.006
    bev.segments = 2
    plaque.data.materials.append(mat_brass)
    link_to_collection(plaque, col)
    objs.append(plaque)

    # 5. Texto 3D "Academia Vesper" sobre la placa frontal
    bpy.ops.object.text_add(location=(0.0, -0.280, 0.338), rotation=(math.pi * 0.5, 0.0, 0.0))
    txt = bpy.context.active_object
    txt.name = "Pedestal_PlaqueText"
    txt.data.body = "Academia\nVesper"
    txt.data.align_x = 'CENTER'
    txt.data.align_y = 'CENTER'
    txt.data.size = 0.039
    txt.data.space_line = 1.05
    txt.data.extrude = 0.003
    txt.data.materials.append(mat_engraved)
    link_to_collection(txt, col)
    objs.append(txt)

    return objs


# ==============================================================================
# 2. FIGURA DE BAILARINA BELLA (1929) — ALTA RESOLUCIÓN Y ANATOMÍA FIEL
# ==============================================================================

def build_bella_figure(col, mat_marble, mat_gold, base_z=0.71):
    """
    Construye la bailarina Bella (1.68 m de altura sobre base_z=0.71 m -> total ~2.39 m):
    - De puntillas sobre la pierna derecha, pierna izquierda doblada en passé.
    - Tutú clásico plisado de doble volante con drapeados frontales y laterales.
    - Corpiño ajustado con ribete dorado en V.
    - Brazos extendidos con gracia y manos con dedos esculpidos.
    - Cabeza delicada con relieve facial, moño trasero y tiara dorada.
    """
    objs = []

    # ------------------------------------------------------------------
    # A. TORSO + CUELLO + CABEZA + RELIEVE FACIAL + MOÑO (Malla continua)
    # ------------------------------------------------------------------
    bm_body = bmesh.new()
    # (z, rx_x, ry_frontback, off_x, off_y_front) -> En Blender -Y es frente!
    torso_head = [
        (0.84, 0.112, 0.092, 0.00, 0.000),   # Pelvis base
        (0.91, 0.118, 0.098, 0.00, -0.004),  # Caderas
        (1.01, 0.082, 0.068, 0.00, 0.002),   # Cintura estrecha de corsé
        (1.11, 0.098, 0.082, 0.00, -0.005),  # Costillas
        (1.22, 0.126, 0.104, 0.00, -0.018),  # Busto
        (1.31, 0.144, 0.088, 0.00, -0.006),  # Hombros / clavículas
        (1.37, 0.056, 0.052, 0.00, 0.000),   # Base cuello
        (1.44, 0.040, 0.041, 0.00, -0.004),  # Cuello medio
        (1.485, 0.044, 0.050, 0.00, -0.012), # Mentón / mandíbula
        (1.525, 0.066, 0.080, 0.00, -0.018), # Mejillas / boca
        (1.565, 0.074, 0.088, 0.00, -0.018), # Nariz / pómulos
        (1.605, 0.074, 0.088, 0.00, -0.014), # Ojos / frente
        (1.655, 0.068, 0.082, 0.00, -0.004), # Cráneo superior
        (1.695, 0.046, 0.055, 0.00, 0.006),  # Coronilla
        (1.718, 0.016, 0.020, 0.00, 0.008),  # Cierre
    ]

    rings = []
    segs = 36
    for idx, (z, rx, ry, ox, oy) in enumerate(torso_head):
        def mod_face(ang, ca, sa, lx, ly, ring_i=idx):
            dz = 0.0
            # -Y es el frente (sa < 0)
            if ring_i == 4 and sa < -0.20:
                breast_lobe = math.exp(-((abs(ca) - 0.42) ** 2) / 0.11) * (-sa)
                ly -= 0.028 * breast_lobe
            # Mentón y labios delicados (idx 8..9)
            if ring_i == 8 and sa < -0.75:
                ly -= 0.012 * ((-sa - 0.75) / 0.25)
            if ring_i == 9 and sa < -0.82:
                ly -= 0.015 * ((-sa - 0.82) / 0.18)
            # Puente nasal, pómulos y cuencas oculares (idx 10..11)
            if ring_i == 10 and sa < -0.86:
                ly -= 0.026 * ((-sa - 0.86) / 0.14)
            if ring_i == 10 and sa < -0.45 and 0.22 < abs(ca) < 0.70:
                ly -= 0.008
            if ring_i == 11 and sa < -0.62 and 0.16 < abs(ca) < 0.58:
                ly += 0.014  # Cuencas oculares definidas
            if ring_i == 11 and sa < -0.88:
                ly -= 0.012  # Entrecejo
            # Moño clásico recogido en la nuca (idx 10..12)
            if ring_i in (10, 11, 12) and sa > 0.50:
                bun_factor = 1.0 if ring_i == 11 else 0.72
                ly += 0.056 * ((sa - 0.50) / 0.50) * bun_factor
            return lx, ly, dz

        pts = make_ellipse_ring(Vector((ox, oy, base_z + z)), rx, ry, segs=segs, mod_fn=mod_face)
        rings.append(pts)

    add_loft_to_bmesh(bm_body, rings, segs=segs)
    obj_body = build_mesh_obj("Bella_TorsoAndHead", bm_body, mat_marble, col, subsurf_levels=2)
    objs.append(obj_body)

    # Detalles faciales esculpidos (ojos almendrados, labios, nariz y moño definido)
    bm_face = bmesh.new()
    # Nariz esculpida (puente + punta)
    nose_pts = [
        Vector((0.0, -0.098, base_z + 1.608)),
        Vector((0.0, -0.114, base_z + 1.576)),
        Vector((0.0, -0.118, base_z + 1.562)),
        Vector((0.0, -0.102, base_z + 1.554)),
    ]
    add_loft_to_bmesh(bm_face, make_tube_rings(nose_pts, [0.007, 0.009, 0.010, 0.006], segs=10, squish_y=1.15))

    # Párpados / ojos suaves en ambas cuencas
    for side in (-1.0, 1.0):
        eye_pts = [
            Vector((side * 0.016, -0.092, base_z + 1.602)),
            Vector((side * 0.028, -0.095, base_z + 1.604)),
            Vector((side * 0.040, -0.088, base_z + 1.601)),
        ]
        add_loft_to_bmesh(bm_face, make_tube_rings(eye_pts, [0.005, 0.009, 0.004], segs=8))
        # Arco superciliar (ceja)
        brow_pts = [
            Vector((side * 0.014, -0.096, base_z + 1.615)),
            Vector((side * 0.030, -0.098, base_z + 1.619)),
            Vector((side * 0.044, -0.089, base_z + 1.614)),
        ]
        add_loft_to_bmesh(bm_face, make_tube_rings(brow_pts, [0.004, 0.005, 0.003], segs=8))

    # Labios superior e inferior
    for lz, lrad in ((1.534, 0.0055), (1.525, 0.0060)):
        lip_pts = [
            Vector((-0.018, -0.092, base_z + lz)),
            Vector(( 0.000, -0.102, base_z + lz + 0.002)),
            Vector(( 0.018, -0.092, base_z + lz)),
        ]
        add_loft_to_bmesh(bm_face, make_tube_rings(lip_pts, [0.003, lrad, 0.003], segs=8))

    # Moño trasero de bailarina (chignon clásico)
    bmesh.ops.create_uvsphere(bm_face, u_segments=16, v_segments=12, radius=0.044,
                              matrix=Matrix.Translation(Vector((0.0, 0.096, base_z + 1.605))))
    obj_face = build_mesh_obj("Bella_FaceAndBun", bm_face, mat_marble, col, subsurf_levels=1)
    objs.append(obj_face)

    # ------------------------------------------------------------------
    # B. PIERNAS Y ZAPATILLAS DE PUNTA (Derecha en punta, Izquierda en passé)
    # ------------------------------------------------------------------
    bm_legs = bmesh.new()
    # Pierna derecha de apoyo (desde la punta sobre el pedestal hasta la cadera)
    pts_r = [
        Vector((0.005, -0.010, base_z + 0.000)),  # Punta de la zapatilla sobre el pedestal
        Vector((0.010, -0.005, base_z + 0.095)),  # Empeine
        Vector((0.015, 0.002, base_z + 0.180)),   # Tobillo
        Vector((0.020, 0.008, base_z + 0.360)),   # Gemelo (pantorrilla)
        Vector((0.024, -0.004, base_z + 0.520)),  # Rodilla
        Vector((0.036, 0.000, base_z + 0.720)),   # Muslo medio
        Vector((0.048, 0.000, base_z + 0.890)),   # Cadera
    ]
    rads_r = [0.020, 0.032, 0.031, 0.052, 0.046, 0.064, 0.072]
    add_loft_to_bmesh(bm_legs, make_tube_rings(pts_r, rads_r, segs=16))

    # Pierna izquierda doblada en Passé (apoyada con gracia junto a la rodilla derecha)
    pts_l = [
        Vector((-0.048, 0.000, base_z + 0.880)),  # Cadera izquierda
        Vector((-0.155, -0.020, base_z + 0.785)), # Muslo superior
        Vector((-0.265, -0.035, base_z + 0.680)), # Rodilla exterior
        Vector((-0.185, -0.025, base_z + 0.575)), # Pantorrilla
        Vector((-0.095, -0.015, base_z + 0.495)), # Tobillo
        Vector((-0.022, -0.010, base_z + 0.455)), # Punta de zapatilla tocando la pierna derecha
    ]
    rads_l = [0.070, 0.062, 0.046, 0.048, 0.029, 0.018]
    add_loft_to_bmesh(bm_legs, make_tube_rings(pts_l, rads_l, segs=16))
    obj_legs = build_mesh_obj("Bella_Legs", bm_legs, mat_marble, col, subsurf_levels=2)
    objs.append(obj_legs)

    # ------------------------------------------------------------------
    # C. BRAZOS EXTENDIDOS CON GRACIA + MANOS CON DEDOS ESCULPIDOS (SIN HUECOS)
    # ------------------------------------------------------------------
    bm_arms = bmesh.new()
    for side in (-1.0, 1.0):
        pts_arm = [
            Vector((side * 0.082, -0.004, base_z + 1.292)),  # Anclado dentro del torso/hombro
            Vector((side * 0.145, -0.006, base_z + 1.298)),  # Deltoides
            Vector((side * 0.245, -0.008, base_z + 1.275)),  # Bíceps
            Vector((side * 0.365,  0.004, base_z + 1.222)),  # Codo
            Vector((side * 0.485, -0.014, base_z + 1.142)),  # Antebrazo
            Vector((side * 0.575, -0.028, base_z + 1.058)),  # Muñeca
            Vector((side * 0.618, -0.034, base_z + 1.015)),  # Palma integrada
        ]
        rads_arm = [0.050, 0.046, 0.038, 0.034, 0.029, 0.022, 0.024]
        add_loft_to_bmesh(bm_arms, make_tube_rings(pts_arm, rads_arm, segs=14, squish_y=0.76))

        # Palma ligeramente aplanada para conectar suavemente muñeca y dedos
        palm = pts_arm[-1]
        palm_pts = [
            pts_arm[-2] + Vector((side * 0.015, -0.002, -0.015)),
            palm,
            palm + Vector((side * 0.022, -0.004, -0.018)),
        ]
        add_loft_to_bmesh(bm_arms, make_tube_rings(palm_pts, [0.022, 0.024, 0.019], segs=12, squish_y=0.52))

        # 4 dedos finos elegantes + pulgar solapados dentro de la palma
        for f_idx in range(4):
            spread = (f_idx - 1.5) * 0.011
            f_pts = [
                palm + Vector((side * 0.012, spread * 0.85, -0.012)),
                palm + Vector((side * 0.040, spread * 1.10, -0.030)),
                palm + Vector((side * 0.060, spread * 1.20, -0.048)),
            ]
            f_rads = [0.0068, 0.0052, 0.0036]
            add_loft_to_bmesh(bm_arms, make_tube_rings(f_pts, f_rads, segs=8))
        # Pulgar
        t_pts = [
            palm + Vector((side * 0.006, -0.014, -0.008)),
            palm + Vector((side * 0.020, -0.032, -0.026)),
        ]
        add_loft_to_bmesh(bm_arms, make_tube_rings(t_pts, [0.0072, 0.0045], segs=8))

    obj_arms = build_mesh_obj("Bella_ArmsAndHands", bm_arms, mat_marble, col, subsurf_levels=1)
    objs.append(obj_arms)

    # ------------------------------------------------------------------
    # D. TUTÚ CLÁSICO PLISADO (DOBLE CAPA CON DRAPEADO SUPERIOR + SOLIDIFY)
    # ------------------------------------------------------------------
    bm_tutu = bmesh.new()
    tutu_segs = 72
    tutu_rings_count = 9
    tutu_rings = []
    for r in range(tutu_rings_count):
        t = r / (tutu_rings_count - 1)
        rad = 0.095 + t * 0.355
        z_base = base_z + 0.965 - (t ** 1.45) * 0.145
        pts = []
        for s in range(tutu_segs):
            ang = (s / tutu_segs) * math.tau
            ca, sa = math.cos(ang), math.sin(ang)
            pleat = math.sin(ang * 24.0) * 0.018 * (t ** 0.8)
            drape = abs(math.sin(ang * 3.0)) * 0.022 * math.sin(t * math.pi)
            scallop = math.cos(ang * 24.0) * 0.010 * (t ** 2)
            r_eff = rad + scallop
            pts.append(Vector((ca * r_eff, sa * r_eff, z_base + pleat - drape)))
        tutu_rings.append(pts)
    add_loft_to_bmesh(bm_tutu, tutu_rings, segs=tutu_segs, cap_start=False, cap_end=False)

    # Capa superior de sobrefalda drapeada (6 festones clásicos)
    swag_rings = []
    for r in range(6):
        t = r / 5.0
        rad = 0.094 + t * 0.225
        z_base = base_z + 0.985 - (t ** 1.2) * 0.095
        pts = []
        for s in range(tutu_segs):
            ang = (s / tutu_segs) * math.tau
            ca, sa = math.cos(ang), math.sin(ang)
            festoon = abs(math.sin(ang * 3.0)) * 0.032 * (t ** 1.1)
            pleat = math.sin(ang * 18.0) * 0.008 * t
            pts.append(Vector((ca * rad, sa * rad, z_base + pleat - festoon)))
        swag_rings.append(pts)
    add_loft_to_bmesh(bm_tutu, swag_rings, segs=tutu_segs, cap_start=False, cap_end=False)

    obj_tutu = build_mesh_obj("Bella_PleatedTutu", bm_tutu, mat_marble, col, subsurf_levels=1)
    sol = obj_tutu.modifiers.new("Solidify", 'SOLIDIFY')
    sol.thickness = 0.015
    sol.offset = 0.0
    objs.append(obj_tutu)

    # ------------------------------------------------------------------
    # E. CORPIÑO CON RIBETE DORADO CONTINUO EN V Y TIARA DELICADA
    # ------------------------------------------------------------------
    bm_gold = bmesh.new()
    # Ribete dorado en V del escote (por fuera de la superficie del busto)
    for side in (-1.0, 1.0):
        trim_pts = [
            Vector((0.0, -0.098, base_z + 1.140)),
            Vector((side * 0.036, -0.118, base_z + 1.195)),
            Vector((side * 0.056, -0.126, base_z + 1.245)),
            Vector((side * 0.070, -0.104, base_z + 1.298)),
            Vector((side * 0.068,  0.000, base_z + 1.338)),  # Tirante sobre el hombro
            Vector((side * 0.056,  0.092, base_z + 1.265)),  # Espalda
        ]
        add_loft_to_bmesh(bm_gold, make_tube_rings(trim_pts, [0.0068] * len(trim_pts), segs=10))

    # Cinturón dorado fino en la cintura del tutú
    waist_pts = []
    for s in range(33):
        ang = (s / 32.0) * math.tau
        ca, sa = math.cos(ang), math.sin(ang)
        z_v = base_z + 0.992 - (0.014 if sa < 0 else 0.0) * (-sa)
        waist_pts.append(Vector((ca * 0.092, sa * 0.078, z_v)))
    add_loft_to_bmesh(bm_gold, make_tube_rings(waist_pts, [0.006] * len(waist_pts), segs=8))

    # Tiara clásica delicada asentada sobre la cabeza + 5 picos finos
    tiara_pts = []
    tiara_rads = []
    for k in range(15):
        t = k / 14.0
        ang = -math.pi * 0.85 + t * math.pi * 0.70
        tx = math.cos(ang) * 0.061
        ty = math.sin(ang) * 0.068 - 0.005
        tz = base_z + 1.662 + math.sin(t * math.pi) * 0.020
        tiara_pts.append(Vector((tx, ty, tz)))
        tiara_rads.append(0.0042 + 0.0038 * math.sin(t * math.pi))
    add_loft_to_bmesh(bm_gold, make_tube_rings(tiara_pts, tiara_rads, segs=8))

    for p_idx in range(5):
        t = 0.20 + p_idx * 0.15
        ang = -math.pi * 0.85 + t * math.pi * 0.70
        bx = math.cos(ang) * 0.060
        by = math.sin(ang) * 0.067 - 0.005
        bz = base_z + 1.664 + math.sin(t * math.pi) * 0.020
        peak_h = 0.015 + 0.011 * math.sin(t * math.pi)
        pk_pts = [Vector((bx, by, bz)), Vector((bx * 0.94, by * 0.94, bz + peak_h))]
        add_loft_to_bmesh(bm_gold, make_tube_rings(pk_pts, [0.0040, 0.0016], segs=6))

    obj_gold = build_mesh_obj("Bella_GoldTiaraAndTrim", bm_gold, mat_gold, col, subsurf_levels=1)
    objs.append(obj_gold)

    return objs


# ==============================================================================
# 3. RENDER DE VERIFICACIÓN (FRENTE, 3/4, PERFIL, ESPALDA Y PRIMER PLANO)
# ==============================================================================

def render_verification_views(col_scene, target_center_z=1.32):
    scene = bpy.context.scene
    scene.render.engine = 'CYCLES'
    scene.cycles.samples = 48
    scene.cycles.use_denoising = True
    try:
        scene.cycles.device = 'GPU'
        prefs = bpy.context.preferences.addons['cycles'].preferences
        prefs.compute_device_type = 'CUDA'
        prefs.get_devices()
        for d in prefs.devices:
            d.use = True
    except Exception:
        scene.cycles.device = 'CPU'

    scene.render.resolution_x = 768
    scene.render.resolution_y = 1024
    scene.render.image_settings.file_format = 'PNG'

    # Fondo estudio oscuro elegante como la referencia
    world = bpy.data.worlds.new("StudioWorld")
    scene.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes.get("Background")
    bg.inputs["Color"].default_value = (0.045, 0.048, 0.055, 1.0)
    bg.inputs["Strength"].default_value = 0.65

    # Iluminación de estudio 3 puntos (Key cálida, Fill fría suave, Rim trasera)
    def add_area_light(name, loc, target, energy, size, color):
        ldata = bpy.data.lights.new(name, type='AREA')
        ldata.energy = energy
        ldata.size = size
        ldata.color = color
        lobj = bpy.data.objects.new(name, ldata)
        link_to_collection(lobj, col_scene)
        lobj.location = loc
        direction = Vector(target) - Vector(loc)
        lobj.rotation_euler = direction.to_track_quat('-Z', 'Y').to_euler()

    add_area_light("KeyLight", (2.2, -2.6, 3.0), (0, 0, target_center_z), 180.0, 1.8, (1.0, 0.96, 0.90))
    add_area_light("FillLight", (-2.6, -2.0, 2.0), (0, 0, target_center_z), 55.0, 2.4, (0.76, 0.84, 0.98))
    add_area_light("RimLight", (0.2, 2.6, 3.1), (0, 0, target_center_z + 0.3), 140.0, 1.5, (1.0, 0.94, 0.82))

    # Cámara de render
    cam_data = bpy.data.cameras.new("RenderCam")
    cam_data.lens = 55.0
    cam_obj = bpy.data.objects.new("RenderCam", cam_data)
    link_to_collection(cam_obj, col_scene)
    scene.camera = cam_obj

    views = [
        ("01_Frente",      (0.0, -4.15, target_center_z), (0.0, 0.0, target_center_z - 0.05), 55.0),
        ("02_3_4",         (2.45, -3.25, target_center_z + 0.15), (0.0, 0.0, target_center_z - 0.05), 55.0),
        ("03_Perfil",      (4.05, 0.0, target_center_z), (0.0, 0.0, target_center_z - 0.05), 55.0),
        ("04_Espalda",     (0.0, 4.15, target_center_z), (0.0, 0.0, target_center_z - 0.05), 55.0),
        ("05_PrimerPlano", (0.55, -1.65, 2.15), (0.0, 0.0, 2.08), 65.0),
    ]

    for vname, loc, look_at, lens in views:
        cam_data.lens = lens
        cam_obj.location = loc
        direction = Vector(look_at) - Vector(loc)
        cam_obj.rotation_euler = direction.to_track_quat('-Z', 'Y').to_euler()
        scene.render.filepath = os.path.join(RENDER_DIR, f"Bella_{vname}.png")
        bpy.ops.render.render(write_still=True)


# ==============================================================================
# 4. EXPORTACIÓN LOD0 / LOD1 / LOD2 A GLB Y FBX
# ==============================================================================

def count_tris(objs):
    depsgraph = bpy.context.evaluated_depsgraph_get()
    total = 0
    for o in objs:
        eo = o.evaluated_get(depsgraph)
        me = eo.to_mesh()
        me.calc_loop_triangles()
        total += len(me.loop_triangles)
        eo.to_mesh_clear()
    return total


def export_bella_assets(bella_objs):
    # Exportar LOD0 en GLB y FBX (Unity los importa directo)
    bpy.ops.object.select_all(action='DESELECT')
    for o in bella_objs:
        o.select_set(True)

    glb_path = os.path.join(OUT_ART_DIR, "Statue_Bella.glb")
    fbx_path = os.path.join(OUT_ART_DIR, "Statue_Bella.fbx")

    bpy.ops.export_scene.gltf(
        filepath=glb_path,
        use_selection=True,
        export_apply=True,
        export_yup=True,
    )
    bpy.ops.export_scene.fbx(
        filepath=fbx_path,
        use_selection=True,
        apply_unit_scale=True,
        apply_scale_options='FBX_SCALE_ALL',
        use_mesh_modifiers=True,
        bake_space_transform=True,
    )

    lod0_tris = count_tris(bella_objs)
    print(f"[StatueGen] Statue_Bella LOD0 exportada ({lod0_tris} triangulos) -> {fbx_path} y {glb_path}")

    # Exportar LOD1 (~30%) y LOD2 (~10%) aplicando Decimate temporal sobre copias
    for lod_name, ratio in (("LOD1", 0.30), ("LOD2", 0.10)):
        lod_objs = []
        for o in bella_objs:
            if o.type == 'FONT':
                continue
            dup = o.copy()
            dup.data = o.data.copy()
            bpy.context.collection.objects.link(dup)
            dec = dup.modifiers.new("LOD_Decimate", 'DECIMATE')
            dec.ratio = ratio
            lod_objs.append(dup)

        bpy.ops.object.select_all(action='DESELECT')
        for o in lod_objs:
            o.select_set(True)
        lod_fbx = os.path.join(OUT_ART_DIR, f"Statue_Bella_{lod_name}.fbx")
        bpy.ops.export_scene.fbx(
            filepath=lod_fbx,
            use_selection=True,
            apply_unit_scale=True,
            apply_scale_options='FBX_SCALE_ALL',
            use_mesh_modifiers=True,
            bake_space_transform=True,
        )
        lod_tris = count_tris(lod_objs)
        print(f"[StatueGen] Statue_Bella {lod_name} exportada ({lod_tris} triangulos) -> {lod_fbx}")

        for o in lod_objs:
            bpy.data.objects.remove(o, do_unlink=True)


def bake_bella_marble_pbr(mat_marble):
    """
    Hornea mapas PBR 1024x1024 (Albedo, Roughness, Normal, AO) del mármol procedural
    sobre un plano UV limpio para uso directo en Unity URP.
    """
    tex_dir = os.path.join(OUT_ART_DIR, "Textures")
    os.makedirs(tex_dir, exist_ok=True)

    scene = bpy.context.scene
    scene.render.engine = 'CYCLES'
    scene.cycles.samples = 16
    scene.cycles.use_denoising = False

    bpy.ops.mesh.primitive_plane_add(size=1.0, location=(0.0, 0.0, -5.0))
    bake_plane = bpy.context.active_object
    bake_plane.name = "Marble_BakePlane"
    bake_plane.data.materials.append(mat_marble)

    nt = mat_marble.node_tree
    img_node = nt.nodes.new("ShaderNodeTexImage")
    nt.nodes.active = img_node

    maps = [
        ("Bella_Marble_Albedo.png", 'DIFFUSE', {'COLOR'}, 'sRGB'),
        ("Bella_Marble_Roughness.png", 'ROUGHNESS', set(), 'Non-Color'),
        ("Bella_Marble_Normal.png", 'NORMAL', set(), 'Non-Color'),
    ]
    for fname, bake_type, pass_filter, cs in maps:
        img = bpy.data.images.new(fname, width=1024, height=1024, alpha=False)
        img.colorspace_settings.name = cs
        img_node.image = img
        bpy.ops.object.select_all(action='DESELECT')
        bake_plane.select_set(True)
        bpy.context.view_layer.objects.active = bake_plane
        if pass_filter:
            scene.render.bake.use_pass_direct = False
            scene.render.bake.use_pass_indirect = False
            scene.render.bake.use_pass_color = True
        bpy.ops.object.bake(type=bake_type)
        out_p = os.path.join(tex_dir, fname)
        img.filepath_raw = out_p
        img.file_format = 'PNG'
        img.save()
        print(f"[StatueGen] Baked PBR map -> {out_p}")

    nt.nodes.remove(img_node)
    bpy.data.objects.remove(bake_plane, do_unlink=True)


def main():
    clear_scene()
    col_statue = create_collection("Statue_Bella")
    col_studio = create_collection("RenderStudio")

    mat_marble, mat_gold, mat_brass, mat_engraved = create_bella_materials()
    ped_objs = build_neoclassical_pedestal(col_statue, mat_marble, mat_brass, mat_engraved)
    fig_objs = build_bella_figure(col_statue, mat_marble, mat_gold, base_z=0.71)

    all_objs = ped_objs + fig_objs
    export_bella_assets(all_objs)
    render_verification_views(col_studio, target_center_z=1.30)
    bake_bella_marble_pbr(mat_marble)


if __name__ == "__main__":
    main()
