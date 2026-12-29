"""Conservative garment fitting and small surface-hole repair in rest space."""
from collections import defaultdict, Counter

import numpy as np
from scipy.spatial import cKDTree


def skin_surface(vertices, normals, triangles):
    used = np.unique(np.asarray(triangles, dtype=int).reshape(-1))
    return cKDTree(vertices[used]), vertices[used], normals[used]


def fit_garment(vertices, surface):
    tree, skin, normals = surface
    distance, nearest = tree.query(vertices, k=4)
    weight = 1 / np.maximum(distance, 1e-5) ** 2
    weight /= weight.sum(1)[:, None]
    points = (skin[nearest] * weight[:, :, None]).sum(1)
    direction = (normals[nearest] * weight[:, :, None]).sum(1)
    direction /= np.maximum(np.linalg.norm(direction, axis=1)[:, None], 1e-8)
    signed = ((vertices - points) * direction).sum(1)
    amount = np.where(distance[:, 0] < .065, np.clip(.007 - signed, 0, .035), 0)
    return vertices + direction * amount[:, None]


def refine_garment(vertices, normals, surface, subs):
    """Resolve remaining skin penetrations against garment triangles."""
    _, skin, skin_normals = surface
    triangles = np.concatenate([np.asarray(t, int).reshape(-1, 3) for _, t in subs])
    if not len(triangles):
        return vertices
    vertices = vertices.copy()
    for _ in range(3):
        corners = vertices[triangles]
        centers = corners.mean(1)
        geometric = np.cross(corners[:, 1] - corners[:, 0], corners[:, 2] - corners[:, 0])
        geometric /= np.maximum(np.linalg.norm(geometric, axis=1)[:, None], 1e-8)
        average = normals[triangles].mean(1)
        geometric[(geometric * average).sum(1) < 0] *= -1
        tree = cKDTree(centers)
        displacement = np.zeros(len(vertices))
        low, high = vertices.min(0) - .05, vertices.max(0) + .05
        near = np.flatnonzero(((skin >= low) & (skin <= high)).all(1))
        for start in range(0, len(near), 1024):
            pick = near[start:start + 1024]
            points = skin[pick]
            _, idx = tree.query(points, k=min(32, len(triangles)))
            if idx.ndim == 1:
                idx = idx[:, None]
            t, normal = corners[idx], geometric[idx]
            a = t[:, :, 0]; u = t[:, :, 1] - a; w = t[:, :, 2] - a
            delta = points[:, None, :] - a
            uu = (u*u).sum(2); uw = (u*w).sum(2); ww = (w*w).sum(2)
            du = (delta*u).sum(2); dw = (delta*w).sum(2)
            den = uu*ww - uw*uw
            safe = np.where(abs(den) > 1e-12, den, 1)
            b = (ww*du - uw*dw) / safe; c = (uu*dw - uw*du) / safe
            signed = (delta * normal).sum(2)
            valid = ((abs(den) > 1e-12) & (b >= 0) & (c >= 0) & (b+c <= 1)
                     & ((skin_normals[pick, None, :] * normal).sum(2) > .5)
                     & (signed > -.02) & (signed < .04))
            scores = np.where(valid, abs(signed), 1e6)
            best = scores.argmin(1); rows = np.arange(len(pick))
            hit = (scores[rows, best] < 1e5) & (signed[rows, best] > -.003)
            if not hit.any():
                continue
            faces = triangles[idx[rows[hit], best[hit]]]
            amount = np.minimum(signed[rows[hit], best[hit]] + .004, .025)
            np.maximum.at(displacement, faces.reshape(-1), np.repeat(amount, 3))
        if displacement.max(initial=0) < .001:
            break
        # Spread the correction to adjacent vertices to avoid sharp ridges.
        spread = np.zeros(len(vertices)); count = np.zeros(len(vertices))
        for a, b in ((0, 1), (1, 2), (2, 0)):
            np.add.at(spread, triangles[:, a], displacement[triangles[:, b]])
            np.add.at(spread, triangles[:, b], displacement[triangles[:, a]])
            np.add.at(count, triangles[:, a], 1); np.add.at(count, triangles[:, b], 1)
        displacement = np.maximum(displacement, .65 * spread / np.maximum(count, 1))
        vertices += normals * displacement[:, None]
    return vertices


def close_small_holes(vertices, normals, uv, ids, weights, subs):
    """Close small enclosed fabric gaps while retaining cuffs and hems."""
    if not subs:
        return vertices, normals, uv, ids, weights, subs
    _, representatives, welded = np.unique(np.round(vertices, 5), axis=0,
                                            return_index=True, return_inverse=True)
    edges = defaultdict(list)
    for material, triangles in subs:
        for a, b, c in np.asarray(triangles).reshape(-1, 3):
            for x, y in ((a, b), (b, c), (c, a)):
                wx, wy = int(welded[x]), int(welded[y])
                if wx != wy:
                    edges[tuple(sorted((wx, wy)))].append((int(x), int(y), material))
    boundary = {key: value[0] for key, value in edges.items() if len(value) == 1}
    adjacent = defaultdict(list)
    for a, b in boundary:
        adjacent[a].append(b); adjacent[b].append(a)
    visited = set()
    additions = defaultdict(list)
    for start in adjacent:
        if start in visited:
            continue
        stack, loop = [start], []
        visited.add(start)
        while stack:
            node = stack.pop(); loop.append(node)
            for neighbor in adjacent[node]:
                if neighbor not in visited:
                    visited.add(neighbor); stack.append(neighbor)
        if not 3 <= len(loop) <= 128 or any(len(adjacent[x]) != 2 for x in loop):
            continue
        ring = representatives[loop]
        points = vertices[ring]
        if np.linalg.norm(np.ptp(points, axis=0)) > .16:
            continue
        center = points.mean(0)
        normal = normals[ring].mean(0)
        length = np.linalg.norm(normal)
        if length < .6:
            continue
        normal /= length
        _, _, axes = np.linalg.svd(points - center, full_matrices=False)
        if abs(np.dot(axes[-1], normal)) < .72:
            continue  # An opening around a limb or the neck.
        boundary_edges = [boundary[tuple(sorted((a, b)))] for a in loop for b in adjacent[a] if a < b]
        material = Counter(e[2] for e in boundary_edges).most_common(1)[0][0]
        influences = Counter()
        for vertex in ring:
            for bone, weight in zip(ids[vertex], weights[vertex]):
                influences[int(bone)] += float(weight)
        strongest = influences.most_common(4)
        total = sum(w for _, w in strongest)
        if total <= 1e-8:
            continue
        bone_ids = np.zeros((1, 4), dtype=ids.dtype)
        bone_weights = np.zeros((1, 4), dtype=weights.dtype)
        for j, (bone, weight) in enumerate(strongest):
            bone_ids[0, j], bone_weights[0, j] = bone, weight / total
        center_index = len(vertices)
        vertices = np.vstack((vertices, center + normal * .001))
        normals = np.vstack((normals, normal))
        # Use a nearby UV chart if the ring crosses an atlas seam.
        ring_uv = uv[ring]
        if np.max(np.ptp(ring_uv, axis=0)) > .25:
            ring_uv = ring_uv[np.linalg.norm(ring_uv - ring_uv[0], axis=1) < .15]
        uv = np.vstack((uv, ring_uv.mean(0)))
        ids = np.vstack((ids, bone_ids)); weights = np.vstack((weights, bone_weights))
        for a, b, _ in boundary_edges:
            additions[material].append((b, a, center_index))
    result = []
    for material, triangles in subs:
        extra = additions.pop(material, None)
        result.append((material, np.vstack((triangles, extra)) if extra else triangles))
    return vertices, normals, uv, ids, weights, result
