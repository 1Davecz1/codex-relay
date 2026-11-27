"""Run with graphifyy installed. The scan deliberately excludes user and runtime data."""
from pathlib import Path
import json
import tempfile
from graphify.extract import extract

root = Path(__file__).resolve().parents[1]
sources = []
for component in ("RelayClient", "HomeServer", "SchoolClient", "tools"):
    folder = root / component
    for file in folder.rglob("*"):
        parts = file.relative_to(folder).parts
        if any(p.lower() in {"bin", "obj", "cache", "workspace", "saved_chats", "node_modules", "__pycache__"} for p in parts):
            continue
        if file.is_file() and file.suffix.lower() in {".cs", ".js", ".xaml", ".csproj", ".bat", ".py", ".manifest"}:
            sources.append(file)
sources += [p for p in (root/"AGENTS.md", root/"README.md", root/"HomeServer/package.json") if p.exists()]
sources.sort()
with tempfile.TemporaryDirectory() as cache:
    graph = extract([p for p in sources if p.suffix in {".cs", ".js", ".py"}], root=root, cache_root=Path(cache), parallel=False)
paths = [p.relative_to(root).as_posix() for p in sources]
graph["files"] = paths
graph["file_relationships"] = [
    {"source": p, "target": p+".cs", "relation": "code_behind"}
    for p in paths if p.endswith(".xaml") and p+".cs" in paths
]
graph["generator"] = "graphify.extract"
out = root/"graphify_map.json"
temp = out.with_suffix(".tmp")
temp.write_text(json.dumps(graph, ensure_ascii=False, indent=2), encoding="utf-8")
temp.replace(out)
print(f"{len(paths)} files; {len(graph['nodes'])} nodes; {len(graph['edges'])} structural edges")

