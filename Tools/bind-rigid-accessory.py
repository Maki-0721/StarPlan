"""Rebind one connected GLB accessory to a bone and optionally adjust its grip position."""

import argparse
import json
from pathlib import Path
import struct


FORMATS = {5121: "B", 5123: "H", 5125: "I", 5126: "f"}
WIDTHS = {"SCALAR": 1, "VEC3": 3, "VEC4": 4}
GLB_MAGIC, JSON_CHUNK, BIN_CHUNK = 0x46546C67, 0x4E4F534A, 0x004E4942


def read_glb(source):
    with source.open("rb") as stream:
        header = struct.unpack("<IIIII", stream.read(20))
        magic, version, total_size, document_size, doc_type = header
        if (magic, version, doc_type) != (GLB_MAGIC, 2, JSON_CHUNK) or total_size != source.stat().st_size:
            raise ValueError("Expected a complete glTF 2.0 GLB")
        document = json.loads(stream.read(document_size))
        payload_size, payload_type = struct.unpack("<II", stream.read(8))
        if payload_type != BIN_CHUNK or total_size != 28 + document_size + payload_size:
            raise ValueError("Expected one binary data chunk")
        return document, bytearray(stream.read(payload_size))


def accessor(document, index):
    entry = document["accessors"][index]
    view = document["bufferViews"][entry["bufferView"]]
    if "sparse" in entry or view["buffer"] != 0:
        raise ValueError("Expected ordinary accessors in the embedded binary buffer")
    cell = struct.Struct("<" + FORMATS[entry["componentType"]] * WIDTHS[entry["type"]])
    start = view.get("byteOffset", 0) + entry.get("byteOffset", 0)
    step = view.get("byteStride", cell.size)
    return entry, cell, [start + index * step for index in range(entry["count"])]


def component(positions, indices, seed):
    # Match copies of the same position at UV or normal seams.
    welded = {}
    mapping = []
    for position in positions:
        key = tuple(round(value, 5) for value in position)
        mapping.append(welded.setdefault(key, len(welded)))
    parents = list(range(len(welded)))

    def root(index):
        while parents[index] != index:
            parents[index] = parents[parents[index]]
            index = parents[index]
        return index

    for index in range(0, len(indices), 3):
        first, second, third = indices[index:index + 3]
        joined = root(mapping[first])
        parents[root(mapping[second])] = joined
        parents[root(mapping[third])] = joined
    anchor = root(mapping[seed])
    return [index for index, vertex in enumerate(mapping) if root(vertex) == anchor]


def bind(document, payload, seed, bone, expected, translation=None):
    parent = next(node for node in document["nodes"] if "mesh" in node and "skin" in node)
    primitive, = document["meshes"][parent["mesh"]]["primitives"]
    if primitive.get("mode", 4) != 4:
        raise ValueError("Expected triangular geometry")
    attributes = primitive["attributes"]
    position_entry, xyz, position_offsets = accessor(document, attributes["POSITION"])
    _, idx, triangle_offsets = accessor(document, primitive["indices"])
    positions = [xyz.unpack_from(payload, offset) for offset in position_offsets]
    indices = [idx.unpack_from(payload, offset)[0] for offset in triangle_offsets]
    vertices = component(positions, indices, seed)
    if len(vertices) != expected:
        raise ValueError(f"Expected {expected} vertices at the anchor, found {len(vertices)}")

    skin = document["skins"][parent["skin"]]
    target = next(index for index, node in enumerate(skin["joints"]) if document["nodes"][node]["name"] == bone)
    joint_entry, joints, joint_offsets = accessor(document, attributes["JOINTS_0"])
    weight_entry, weights, weight_offsets = accessor(document, attributes["WEIGHTS_0"])
    if "min" in joint_entry or "max" in joint_entry or "min" in weight_entry or "max" in weight_entry:
        raise ValueError("Skin attribute bounds must be recomputed for this export")
    weight_type = weight_entry["componentType"]
    full = 1 if weight_type == 5126 else {5121: 255, 5123: 65535}[weight_type]
    for index in vertices:
        joints.pack_into(payload, joint_offsets[index], target, 0, 0, 0)
        weights.pack_into(payload, weight_offsets[index], full, 0, 0, 0)
    if translation is not None:
        if position_entry["componentType"] != 5126:
            raise ValueError("Grip translation requires floating-point positions")
        for index in vertices:
            xyz.pack_into(payload, position_offsets[index], *(a + b for a, b in zip(positions[index], translation)))
        axes = tuple(zip(*(xyz.unpack_from(payload, offset) for offset in position_offsets)))
        position_entry["min"] = [min(axis) for axis in axes]
        position_entry["max"] = [max(axis) for axis in axes]
    return len(vertices)


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("source", type=Path)
    cli.add_argument("destination", type=Path)
    cli.add_argument("anchor_vertex", type=int)
    cli.add_argument("bone")
    cli.add_argument("expected_vertices", type=int)
    cli.add_argument("--translate", type=float, nargs=3, help="Grip offset in the GLB model's local space")
    args = cli.parse_args()
    if args.source.resolve() == args.destination.resolve():
        cli.error("Write to a copy to preserve the original")
    document, payload = read_glb(args.source)
    changed = bind(document, payload, args.anchor_vertex, args.bone, args.expected_vertices, args.translate)
    encoded = json.dumps(document, separators=(",", ":"), ensure_ascii=False).encode("utf-8")
    encoded += b" " * (-len(encoded) % 4)
    with args.destination.open("wb") as stream:
        stream.write(struct.pack("<IIIII", GLB_MAGIC, 2, 28 + len(encoded) + len(payload), len(encoded), JSON_CHUNK))
        stream.write(encoded)
        stream.write(struct.pack("<II", len(payload), BIN_CHUNK))
        stream.write(payload)
    print(f"{args.destination.name}: {changed} vertices rigidly bound to {args.bone}")


if __name__ == "__main__":
    main()
