"""Run using Blender --background --factory-startup --python-exit-code 1 --python Test-Blender.py."""
from pathlib import Path
import base64
import struct
import bpy
import bmesh

source = (Path(__file__).resolve().parent / "Editor/CrossingReview.cs").read_text(encoding="utf8")
script = source.split('@"# Run in Blender', 1)[1].split('select_spot()";', 1)[0]
script = '# Run in Blender' + script + 'select_spot()'
payload = base64.b64encode(struct.pack('<6f', 1,1, 0,0, 1,0)).decode()
mesh = bpy.data.meshes.new('Test')
mesh.from_pydata([(2,2,0),(1,1,0),(0,1,0),(0,0,0),(1,0,0)], [], [(3,4,1,2)])
uv = mesh.uv_layers.new()
for loop in mesh.loops:
    uv.data[loop.index].uv = mesh.vertices[loop.vertex_index].co.xy
obj = bpy.data.objects.new('Test garment', mesh)
bpy.context.collection.objects.link(obj)
bpy.context.view_layer.update()
original = bpy.context.active_object

def run(name, expected=None):
    try:
        exec(script, dict(mesh_name=name, little=True, payload=payload, pos_payload=''))
    except RuntimeError as error:
        if not expected or expected not in str(error):
            raise
    else:
        assert not expected, 'expected refusal'

run('Missing', 'TARGET')
assert bpy.context.active_object == original
run(obj.name)
def selected():
    bm = bmesh.from_edit_mesh(mesh)
    return {v.index for v in bm.verts if v.select}
assert selected() == {1,3,4}, selected()
run(obj.name)
assert selected() == {1,3,4}
bm = bmesh.from_edit_mesh(mesh)
bmesh.ops.duplicate(bm, geom=list(bm.faces))
bm.verts.index_update()
bmesh.update_edit_mesh(mesh)
before = selected()
run(obj.name, 'ambiguous')
assert selected() == before
payload = base64.b64encode(struct.pack('<6f', 7,1, 0,0, 1,0)).decode()
run(obj.name, 'missing')
assert selected() == before
print('PASS: missing object, reordered quad, Edit Mode, overlapping UVs, unmatched UVs')
