# Fingerprints of each weight and of the graph around them, to compare two copies of a model without having both.
import hashlib, sys, onnx
from onnx import numpy_helper
from onnx.external_data_helper import load_external_data_for_model
path, folder = sys.argv[1], sys.argv[2]
m = onnx.load(path, load_external_data=False)
load_external_data_for_model(m, folder)
sha = lambda b: hashlib.sha256(b).hexdigest()
rows = sorted(f"{t.name} {t.data_type} {list(t.dims)} {sha(numpy_helper.to_array(t).tobytes())}" for t in m.graph.initializer)
for r in rows: print("TENSOR", r)
def strip(g):
    del g.initializer[:]
    del g.value_info[:]
strip(m.graph)
nodes = [n.SerializeToString(deterministic=True) for n in m.graph.node]
print("NODES in order", len(nodes), sha(b"".join(nodes)))
print("NODES sorted", len(nodes), sha(b"".join(sorted(nodes))))
print("INOUT", sha(b"".join(x.SerializeToString(deterministic=True) for x in [*m.graph.input, *m.graph.output])))
print("META", sorted((p.key, p.value[:80]) for p in m.metadata_props), [(o.domain, o.version) for o in m.opset_import], m.ir_version)
print("ALL", len(rows), sha("\n".join(rows).encode()))
