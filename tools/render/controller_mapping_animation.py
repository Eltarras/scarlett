"""Render six camera poses and their transitions for Settings → Controller.

blender -b "/path/to/ROG Xbox Ally X.blend" -t 8 -P controller_mapping_animation.py
Requires ImageMagick for packing the transparent PNG frames.
"""

from itertools import combinations
import json
import math
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory

import bpy
import numpy as np
from mathutils import Vector

default_output = Path(__file__).resolve().parents[2] / "Scarlett/Assets/ControllerMapping"
args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
output = Path(args[0]).resolve() if args else default_output
output.mkdir(parents=True, exist_ok=True)
scene = bpy.context.scene
width, height = 640, 384
frame_count, fps, columns = 18, 24, 5
scene.render.resolution_x = width
scene.render.resolution_y = height
scene.render.resolution_percentage = 100
scene.render.film_transparent = True
scene.cycles.samples = 14
scene.cycles.use_denoising = True
scene.cycles.use_animated_seed = False
scene.render.image_settings.file_format = "PNG"
scene.render.image_settings.color_mode = "RGBA"
for obj in bpy.data.collections["06 · Display splash"].objects:
    obj.hide_render = True

camera_data = bpy.data.cameras.new("Mapping camera")
camera_data.type = "ORTHO"
camera_data.ortho_scale = .334
camera = bpy.data.objects.new("Mapping camera", camera_data)
scene.collection.objects.link(camera)
scene.camera = camera

# Angles use the device's own left and right, including when viewed from behind.
# Keep the high views off the vertical axis so the screen never flips over.
poses = {
    "front-left": (-23, 18),
    "front-right": (23, 18),
    "top-left": (-37, 65),
    "top-right": (37, 65),
    "back-left": (-151, 22),
    "back-right": (151, 22),
}
target = Vector((0, .016, -.001))
bpy.context.view_layer.update()
device = bpy.data.collections["ROG Xbox Ally X · RC73XA"]
points = np.array([tuple(obj.matrix_world @ vert.co - target)
                   for obj in device.all_objects if obj.type == "MESH" and not obj.hide_render
                   for vert in obj.data.vertices])


def render(path, heading, elevation):
    az, el = map(math.radians, (heading, elevation))
    direction = Vector((math.sin(az) * math.cos(el), -math.cos(az) * math.cos(el), math.sin(el)))
    camera.location = target + direction * .49
    orientation = (-direction).to_track_quat("-Z", "Y")
    camera.rotation_euler = orientation.to_euler()
    # Long turns can put the controller diagonally across the viewport.
    # Fit the outline to the same padded frame in both playback directions.
    up = np.array(tuple(orientation @ Vector((0, 1, 0))))
    right = np.array(tuple(orientation @ Vector((1, 0, 0))))
    vertical = np.max(abs(points @ up)) * 2 * width / (height - 36)
    horizontal = np.max(abs(points @ right)) * 2 * width / (width - 36)
    camera_data.ortho_scale = max(.334, vertical, horizontal)
    scene.render.filepath = str(path)
    bpy.ops.render.render(write_still=True)


def pack(frames, path):
    subprocess.run(["magick", "montage", *map(str, frames), "-background", "none",
                    "-tile", f"{columns}x", "-geometry", f"{width}x{height}+0+0",
                    "-strip", "-define", "png:color-type=6", str(path)], check=True)


manifest = {
    "frameWidth": width,
    "frameHeight": height,
    "fps": fps,
    "framesPerTransition": frame_count,
    "atlasColumns": columns,
    "poses": {name: name + ".png" for name in poses},
    "transitions": {name: {} for name in poses},
}
for name, angles in poses.items():
    render(output / manifest["poses"][name], *angles)

for source, destination in combinations(poses, 2):
    az, el = poses[source]
    end_az, end_el = poses[destination]
    az_travel = (end_az - az + 180) % 360 - 180
    atlas = f"{source}--{destination}.png"
    with TemporaryDirectory() as work:
        frames = [output / manifest["poses"][source]]
        for i in range(1, frame_count - 1):
            t = i / (frame_count - 1)
            eased = t * t * (3 - 2 * t)
            path = Path(work) / f"{i:02}.png"
            render(path, az + az_travel * eased, el + (end_el - el) * eased)
            frames.append(path)
        frames.append(output / manifest["poses"][destination])
        pack(frames, output / atlas)
    manifest["transitions"][source][destination] = {"atlas": atlas, "reverse": False}
    manifest["transitions"][destination][source] = {"atlas": atlas, "reverse": True}
    print(f"Finished {source} ↔ {destination}", flush=True)

(output / "views.json").write_text(json.dumps(manifest, indent=2) + "\n")
