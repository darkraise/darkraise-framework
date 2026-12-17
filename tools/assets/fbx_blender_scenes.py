"""Builds the FBX conformance scenes in Blender and exports each as FBX and as GLB.

Run by tools/assets/fbx_conformance.py inside Blender:
    blender -b --factory-startup --python tools/assets/fbx_blender_scenes.py -- <cases folder>

Each case is a fresh scene saved as <cases>/<case>/<case>.fbx and <case>.glb. Every texture is an image this script
draws, so the set holds no third-party content.
"""

import math
import os
import sys

import bpy


def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def mesh_object(name, vertices, faces, location=(0, 0, 0), rotation=(0, 0, 0), scale=(1, 1, 1), parent=None, mesh=None):
    if mesh is None:
        mesh = bpy.data.meshes.new(name)
        mesh.from_pydata(vertices, [], faces)
        mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    obj.location = location
    obj.rotation_euler = [math.radians(a) for a in rotation]
    obj.scale = scale
    obj.parent = parent
    return obj


def empty(name, location=(0, 0, 0), rotation=(0, 0, 0), scale=(1, 1, 1), parent=None):
    obj = bpy.data.objects.new(name, None)
    bpy.context.scene.collection.objects.link(obj)
    obj.location = location
    obj.rotation_euler = [math.radians(a) for a in rotation]
    obj.scale = scale
    obj.parent = parent
    return obj


CUBE_VERTICES = [(-1, -1, -1), (1, -1, -1), (1, 1, -1), (-1, 1, -1), (-1, -1, 1), (1, -1, 1), (1, 1, 1), (-1, 1, 1)]
CUBE_FACES = [(0, 3, 2, 1), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)]


def unwrap(obj, name="UVMap", scale=1.0, offset=(0.0, 0.0)):
    """A UV map: each face's corners on the unit square's corners, scaled and moved."""
    layer = obj.data.uv_layers.new(name=name)
    square = [(0, 0), (1, 0), (1, 1), (0, 1)]
    for polygon in obj.data.polygons:
        for corner, loop in enumerate(polygon.loop_indices):
            u, v = square[corner % 4]
            layer.data[loop].uv = (u * scale + offset[0], v * scale + offset[1])
    return layer


def material(name, colour=(0.8, 0.8, 0.8, 1.0), roughness=0.5, metallic=0.0, alpha=1.0, emission=None):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes["Principled BSDF"]
    bsdf.inputs["Base Color"].default_value = colour
    bsdf.inputs["Roughness"].default_value = roughness
    bsdf.inputs["Metallic"].default_value = metallic
    bsdf.inputs["Alpha"].default_value = alpha
    if emission is not None:
        bsdf.inputs["Emission Color"].default_value = (*emission, 1.0)
        bsdf.inputs["Emission Strength"].default_value = 1.0
    if alpha < 1:
        mat.surface_render_method = "BLENDED"
    return mat


def drawn_image(name, folder, non_colour=False):
    """A 4 x 4 PNG of distinct colours, saved in folder and packed into the .blend."""
    image = bpy.data.images.new(name, 4, 4, alpha=True)
    pixels = []
    for y in range(4):
        for x in range(4):
            pixels += [x / 3, y / 3, (x + y) / 6, 1.0]
    image.pixels = pixels
    os.makedirs(folder, exist_ok=True)
    image.filepath_raw = os.path.join(folder, name + ".png")
    image.file_format = "PNG"
    image.save()
    if non_colour:
        image.colorspace_settings.name = "Non-Color"
    return image


def link_texture(mat, image, socket):
    nodes = mat.node_tree.nodes
    bsdf = nodes["Principled BSDF"]
    texture = nodes.new("ShaderNodeTexImage")
    texture.image = image
    if socket == "Normal":
        normal_map = nodes.new("ShaderNodeNormalMap")
        mat.node_tree.links.new(texture.outputs["Color"], normal_map.inputs["Color"])
        mat.node_tree.links.new(normal_map.outputs["Normal"], bsdf.inputs["Normal"])
    else:
        mat.node_tree.links.new(texture.outputs["Color"], bsdf.inputs[socket])


def export(folder, case, fbx_options=None, embed=False):
    os.makedirs(folder, exist_ok=True)
    options = dict(
        use_selection=False,
        object_types={"EMPTY", "MESH"},
        mesh_smooth_type="FACE",
        add_leaf_bones=False,
        bake_anim=False,
        use_tspace=False,
        colors_type="SRGB",
        apply_scale_options="FBX_SCALE_NONE",
        path_mode="COPY" if embed else "RELATIVE",
        embed_textures=embed,
    )
    options.update(fbx_options or {})
    bpy.ops.export_scene.fbx(filepath=os.path.join(folder, case + ".fbx"), **options)
    bpy.ops.export_scene.gltf(
        filepath=os.path.join(folder, case + ".glb"),
        export_format="GLB",
        export_yup=True,
        export_apply=False,
        export_texcoords=True,
        export_normals=True,
        export_tangents=False,
        export_materials="EXPORT",
        export_vertex_color="ACTIVE",
        export_animations=False,
        export_cameras=False,
        export_lights=False,
    )


def case_cube(out):
    reset()
    obj = mesh_object("Cube", CUBE_VERTICES, CUBE_FACES)
    unwrap(obj)
    obj.data.materials.append(material("Brick", (0.8, 0.2, 0.1, 1.0), roughness=0.4, metallic=0.3))
    export(out, "cube")


def case_ngon(out):
    reset()
    l_shape = [(0, 0, 0), (2, 0, 0), (2, 1, 0), (1, 1, 0), (1, 2, 0), (0, 2, 0)]
    hexagon = [(4 + math.cos(a * math.pi / 3), math.sin(a * math.pi / 3), 0.5) for a in range(6)]
    obj = mesh_object("Ngons", l_shape + hexagon, [tuple(range(6)), tuple(range(6, 12))])
    for polygon in obj.data.polygons:
        polygon.use_smooth = True
    export(out, "ngon")


def case_hierarchy(out):
    reset()
    root = empty("Root", (1, 2, 3), (10, 20, 30), (1, 2, 1))
    arm = mesh_object("Arm", CUBE_VERTICES, CUBE_FACES, (0, 1, 0), (0, 0, 45), (0.5, 0.5, 0.5), parent=root)
    mesh_object("Hand", [(0, 0, 0), (1, 0, 0), (1, 1, 0), (0, 1, 0)], [(0, 1, 2, 3)], (0, 0, 2), (90, 0, 0), parent=arm)
    export(out, "hierarchy")


def case_materials(out):
    reset()
    vertices = [(x, y, 0) for y in range(3) for x in range(3)]
    faces = [(0, 1, 4, 3), (1, 2, 5, 4), (3, 4, 7, 6), (4, 5, 8, 7)]
    obj = mesh_object("Checker", vertices, faces)
    obj.data.materials.append(material("Red", (0.9, 0.05, 0.05, 1.0), roughness=0.2))
    obj.data.materials.append(material("Blue", (0.05, 0.05, 0.9, 1.0), roughness=0.9))
    for index, polygon in enumerate(obj.data.polygons):
        polygon.material_index = index % 2
    export(out, "materials")


def case_colours(out):
    reset()
    obj = mesh_object("Painted", CUBE_VERTICES, CUBE_FACES)
    attribute = obj.data.color_attributes.new("Col", "FLOAT_COLOR", "CORNER")
    for loop in obj.data.loops:
        x, y, z = obj.data.vertices[loop.vertex_index].co
        attribute.data[loop.index].color = ((x + 1) / 2, (y + 1) / 2, (z + 1) / 2, 1.0)
    obj.data.color_attributes.active_color = attribute
    export(out, "colours")


def case_uv_sets(out):
    reset()
    obj = mesh_object("Twice", [(0, 0, 0), (1, 0, 0), (1, 1, 0), (0, 1, 0)], [(0, 1, 2, 3)])
    unwrap(obj, "First")
    unwrap(obj, "Second", scale=0.5, offset=(0.25, 0.5))
    export(out, "uv-sets")


def textured(out, case, embed):
    reset()
    obj = mesh_object("Pane", [(0, 0, 0), (1, 0, 0), (1, 1, 0), (0, 1, 0)], [(0, 1, 2, 3)])
    unwrap(obj)
    mat = material("Painted")
    link_texture(mat, drawn_image("paint", os.path.join(out, "textures")), "Base Color")
    obj.data.materials.append(mat)
    export(out, case, embed=embed)


def case_normal_map(out):
    reset()
    obj = mesh_object("Bumpy", [(0, 0, 0), (1, 0, 0), (1, 1, 0), (0, 1, 0)], [(0, 1, 2, 3)])
    unwrap(obj)
    mat = material("Bumpy")
    link_texture(mat, drawn_image("bumps", os.path.join(out, "textures"), non_colour=True), "Normal")
    obj.data.materials.append(mat)
    export(out, "normal-map", embed=True)


def case_transparent(out):
    reset()
    obj = mesh_object("Glass", [(0, 0, 0), (1, 0, 0), (1, 1, 0), (0, 1, 0)], [(0, 1, 2, 3)])
    obj.data.materials.append(material("Glass", (0.2, 0.6, 0.9, 1.0), roughness=0.1, alpha=0.5, emission=(0.1, 0.2, 0.3)))
    export(out, "transparent")


def case_z_up(out):
    reset()
    root = empty("Root", (1, 2, 3), (10, 20, 30))
    mesh_object("Box", CUBE_VERTICES, CUBE_FACES, (0, 0, 2), (0, 30, 0), (1, 1, 3), parent=root)
    export(out, "z-up", {"axis_forward": "Y", "axis_up": "Z"})


def case_instances(out):
    reset()
    first = mesh_object("First", CUBE_VERTICES, CUBE_FACES, (-2, 0, 0))
    mesh_object("Second", None, None, (2, 0, 0), (0, 0, 45), mesh=first.data)
    export(out, "instances")


def case_skinned(out):
    """A column of three rings on a two-bone armature, weighted from one bone to the other, with two actions."""
    reset()
    scene = bpy.context.scene
    scene.render.fps = 24
    armature_data = bpy.data.armatures.new("Rig")
    rig = bpy.data.objects.new("Rig", armature_data)
    scene.collection.objects.link(rig)
    bpy.context.view_layer.objects.active = rig
    bpy.ops.object.mode_set(mode="EDIT")
    root = armature_data.edit_bones.new("Root")
    root.head, root.tail = (0, 0, 0), (0, 0, 1)
    tip = armature_data.edit_bones.new("Tip")
    tip.head, tip.tail = (0, 0, 1), (0, 0, 2)
    tip.parent = root
    tip.use_connect = True
    bpy.ops.object.mode_set(mode="OBJECT")

    vertices = [(x, y, z) for z in (0, 1, 2) for x, y in ((-0.25, -0.25), (0.25, -0.25), (0.25, 0.25), (-0.25, 0.25))]
    faces = [(r * 4 + i, r * 4 + (i + 1) % 4, (r + 1) * 4 + (i + 1) % 4, (r + 1) * 4 + i) for r in range(2) for i in range(4)]
    column = mesh_object("Column", vertices, faces, parent=rig)
    lower = column.vertex_groups.new(name="Root")
    upper = column.vertex_groups.new(name="Tip")
    for index, (_, _, z) in enumerate(vertices):
        lower.add([index], {0: 1.0, 1: 0.5, 2: 0.0}[z], "REPLACE")
        upper.add([index], {0: 0.0, 1: 0.5, 2: 1.0}[z], "REPLACE")
    column.modifiers.new("Rig", "ARMATURE").object = rig

    rig.animation_data_create()
    for name, bone, axis, degrees in (("Bend", "Tip", 0, 60), ("Twist", "Root", 2, 90)):
        action = bpy.data.actions.new(name)
        action.use_fake_user = True
        rig.animation_data.action = action
        pose = rig.pose.bones[bone]
        pose.rotation_mode = "XYZ"
        for frame, amount in ((1, 0), (11, degrees / 2), (21, degrees)):
            angles = [0.0, 0.0, 0.0]
            angles[axis] = math.radians(amount)
            pose.rotation_euler = angles
            pose.keyframe_insert("rotation_euler", frame=frame)
        pose.rotation_euler = (0, 0, 0)
    rig.animation_data.action = None
    scene.frame_start, scene.frame_end = 1, 21

    os.makedirs(out, exist_ok=True)
    bpy.ops.export_scene.fbx(
        filepath=os.path.join(out, "skinned.fbx"),
        object_types={"ARMATURE", "MESH", "EMPTY"},
        add_leaf_bones=False,
        bake_anim=True,
        bake_anim_use_all_actions=True,
        bake_anim_use_nla_strips=False,
        bake_anim_force_startend_keying=True,
        bake_anim_step=1.0,
        bake_anim_simplify_factor=0.0,
        apply_scale_options="FBX_SCALE_NONE",
        use_tspace=False,
    )
    bpy.ops.export_scene.gltf(
        filepath=os.path.join(out, "skinned.glb"),
        export_format="GLB",
        export_yup=True,
        export_apply=False,
        export_animations=True,
        export_animation_mode="ACTIONS",
        export_force_sampling=True,
        export_frame_step=1,
        export_cameras=False,
        export_lights=False,
    )


CASES = {
    "cube": case_cube,
    "ngon": case_ngon,
    "hierarchy": case_hierarchy,
    "materials": case_materials,
    "colours": case_colours,
    "uv-sets": case_uv_sets,
    "textured-embedded": lambda out: textured(out, "textured-embedded", True),
    "textured-external": lambda out: textured(out, "textured-external", False),
    "normal-map": case_normal_map,
    "transparent": case_transparent,
    "z-up": case_z_up,
    "instances": case_instances,
    "skinned": case_skinned,
}


def main():
    cases_folder = sys.argv[sys.argv.index("--") + 1]
    for case, build in CASES.items():
        build(os.path.join(cases_folder, case))
        print(f"wrote {case}")


main()
