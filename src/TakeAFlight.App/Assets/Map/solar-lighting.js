const extent = 8192;
const radians = Math.PI / 180;
const nightLightsMaxZoom = 8;
const maxCachedTiles = 96;
const paletteSize = 512;
const firstElevation = -27;
const lastElevation = -.83;

const stops = [
    [-27, [23, 20, 52], .68],
    [-19, [29, 25, 69], .63],
    [-13, [48, 48, 115], .53],
    [-9, [96, 69, 150], .43],
    [-6, [163, 66, 116], .35],
    [-3.8, [224, 91, 76], .27],
    [-2.1, [243, 148, 67], .15],
    [lastElevation, [255, 224, 155], 0]
];

function toOklab(rgb) {
    const [r, g, b] = rgb.map(byte => {
        const value = byte / 255;
        return value <= .04045 ? value / 12.92 : ((value + .055) / 1.055) ** 2.4;
    });
    const l = Math.cbrt(.4122214708 * r + .5363325363 * g + .0514459929 * b);
    const m = Math.cbrt(.2119034982 * r + .6806995451 * g + .1073969566 * b);
    const s = Math.cbrt(.0883024619 * r + .2817188376 * g + .6299787005 * b);
    return [
        .2104542553 * l + .7936177850 * m - .0040720468 * s,
        1.9779984951 * l - 2.4285922050 * m + .4505937099 * s,
        .0259040371 * l + .7827717662 * m - .8086757660 * s
    ];
}

function toSrgb([lightness, a, b]) {
    const l = (lightness + .3963377774 * a + .2158037573 * b) ** 3;
    const m = (lightness - .1055613458 * a - .0638541728 * b) ** 3;
    const s = (lightness - .0894841775 * a - 1.2914855480 * b) ** 3;
    return [
        4.0767416621 * l - 3.3077115913 * m + .2309699292 * s,
        -1.2684380046 * l + 2.6097574011 * m - .3413193965 * s,
        -.0041960863 * l - .7034186147 * m + 1.7076147010 * s
    ].map(value => Math.max(0, Math.min(1, value <= .0031308 ? 12.92 * value : 1.055 * value ** (1 / 2.4) - .055)));
}

function createPalette() {
    const points = stops.map(([angle, rgb, opacity]) => [angle, ...toOklab(rgb), opacity]);
    const spans = points.slice(1).map((point, i) => point[0] - points[i][0]);
    const rates = spans.map((span, i) => points[i + 1].slice(1).map((value, c) => (value - points[i][c + 1]) / span));
    // Shape-preserving Hermite tangents share the same slope on both sides of a stop.
    const tangents = points.map((_, i) => rates[0].map((_, c) => {
        if (i === 0 || i === points.length - 1) return 0;
        const left = rates[i - 1][c], right = rates[i][c];
        if (left * right <= 0) return 0;
        const w1 = 2 * spans[i] + spans[i - 1], w2 = spans[i] + 2 * spans[i - 1];
        return (w1 + w2) / (w1 / left + w2 / right);
    }));
    const palette = new Float32Array(paletteSize * 4);
    let i = 0;
    for (let sample = 0; sample < paletteSize; sample++) {
        const angle = firstElevation + (lastElevation - firstElevation) * sample / (paletteSize - 1);
        while (i < spans.length - 1 && angle > points[i + 1][0]) i++;
        const t = (angle - points[i][0]) / spans[i];
        const t2 = t * t, t3 = t2 * t;
        const values = tangents[i].map((slope, c) =>
            (2 * t3 - 3 * t2 + 1) * points[i][c + 1] + (t3 - 2 * t2 + t) * spans[i] * slope +
            (-2 * t3 + 3 * t2) * points[i + 1][c + 1] + (t3 - t2) * spans[i] * tangents[i + 1][c]);
        palette.set([...toSrgb(values), values[3]], sample * 4);
    }
    return palette;
}

const palette = createPalette();

function sunDirection(time) {
    const date = new Date(time);
    const year = date.getUTCFullYear();
    const yearStart = Date.UTC(year, 0, 1);
    const gamma = 2 * Math.PI * (time - yearStart - 43200000) / (Date.UTC(year + 1, 0, 1) - yearStart);
    const declination = .006918 - .399912 * Math.cos(gamma) + .070257 * Math.sin(gamma)
        - .006758 * Math.cos(2 * gamma) + .000907 * Math.sin(2 * gamma)
        - .002697 * Math.cos(3 * gamma) + .00148 * Math.sin(3 * gamma);
    const equationMinutes = 229.18 * (.000075 + .001868 * Math.cos(gamma) - .032077 * Math.sin(gamma)
        - .014615 * Math.cos(2 * gamma) - .040849 * Math.sin(2 * gamma));
    const longitude = (180 - (time % 86400000 / 60000 + equationMinutes) * .25) * radians;
    return [Math.cos(declination) * Math.cos(longitude), Math.cos(declination) * Math.sin(longitude), Math.sin(declination)];
}

const fragmentSource = `#version 300 es
precision highp float;
in vec2 v_tile;
in vec2 v_mercator;
uniform vec3 u_sun;
uniform float u_opacity;
uniform sampler2D u_texture;
uniform vec4 u_light_bounds;
out vec4 fragColor;

void main() {
    const float pi = 3.141592653589793;
    float longitude = (v_mercator.x * 2.0 - 1.0) * pi;
    float latitude = atan(sinh((1.0 - 2.0 * v_mercator.y) * pi));
    if (v_mercator.y < 0.0) latitude = pi * .5;
    if (v_mercator.y > 1.0) latitude = -pi * .5;
    vec3 normal = vec3(cos(latitude) * vec2(cos(longitude), sin(longitude)), sin(latitude));
    float elevation = degrees(asin(clamp(dot(normal, u_sun), -1.0, 1.0)));
    if (u_light_bounds.z > 0.0) {
        float night = 1.0 - smoothstep(-18.0, -6.0, elevation);
        vec4 lights = texture(u_texture, u_light_bounds.xy + v_tile * u_light_bounds.zw);
        float luma = dot(lights.rgb, vec3(.2126, .7152, .0722));
        // Tint the premultiplied light color while preserving the tile's original alpha.
        lights.rgb = min(mix(lights.rgb, luma * vec3(1.15, .95, .58), .75), vec3(lights.a));
        fragColor = vec4(lights.rgb * (.55 * night * u_opacity), 0.0);
        return;
    }
    float offset = clamp((elevation - ${firstElevation.toFixed(2)}) / ${(lastElevation - firstElevation).toFixed(2)}, 0.0, 1.0) * ${paletteSize - 1}.0;
    int index = int(offset);
    vec4 color = mix(texelFetch(u_texture, ivec2(index, 0), 0),
        texelFetch(u_texture, ivec2(min(index + 1, ${paletteSize - 1}), 0), 0), fract(offset));
    float alpha = color.a * u_opacity;
    // Screen-space dithering only in the sloping portion of the gradient.
    float noise = fract(52.9829189 * fract(dot(gl_FragCoord.xy, vec2(.06711056, .00583715)))) - .5;
    float gradient = smoothstep(${firstElevation.toFixed(2)}, -24.0, elevation) * (1.0 - smoothstep(-2.0, ${lastElevation.toFixed(2)}, elevation));
    fragColor = vec4(clamp(color.rgb * alpha + noise * gradient * u_opacity / 255.0, 0.0, alpha), alpha);
}`;

function compileShader(gl, type, source) {
    const shader = gl.createShader(type);
    gl.shaderSource(shader, source);
    gl.compileShader(shader);
    if (gl.getShaderParameter(shader, gl.COMPILE_STATUS)) return shader;
    const error = gl.getShaderInfoLog(shader);
    gl.deleteShader(shader);
    throw new Error(error);
}

function createProgram(gl, projection) {
    const vertex = compileShader(gl, gl.VERTEX_SHADER, `#version 300 es
        ${projection.vertexShaderPrelude}
        ${projection.define}
        layout(location = 0) in vec2 a_position;
        uniform vec3 u_tile;
        out highp vec2 v_tile;
        out highp vec2 v_mercator;
        void main() {
            gl_Position = projectTile(a_position);
            v_tile = a_position / ${extent}.0;
            v_mercator = (u_tile.xy + v_tile) * u_tile.z;
        }`);
    const fragment = compileShader(gl, gl.FRAGMENT_SHADER, fragmentSource);
    const program = gl.createProgram();
    gl.attachShader(program, vertex);
    gl.attachShader(program, fragment);
    gl.linkProgram(program);
    gl.deleteShader(vertex);
    gl.deleteShader(fragment);
    if (!gl.getProgramParameter(program, gl.LINK_STATUS)) {
        const error = gl.getProgramInfoLog(program);
        gl.deleteProgram(program);
        throw new Error(error);
    }
    const names = ['u_sun', 'u_opacity', 'u_tile', 'u_texture', 'u_light_bounds', 'u_projection_matrix',
        'u_projection_fallback_matrix', 'u_projection_clipping_plane', 'u_projection_tile_origin',
        'u_projection_tile_origin_position', 'u_projection_transition', 'u_projection_tile_mercator_coords'];
    return { program, locations: Object.fromEntries(names.map(name => [name, gl.getUniformLocation(program, name)])) };
}

function drawTile(gl, args, locations, tile, mesh) {
    const projection = args.getProjectionData({ tileID: { wrap: tile.wrap ?? 0, canonical: tile }, applyGlobeMatrix: true });
    gl.uniform3f(locations.u_tile, tile.x, tile.y, 2 ** -tile.z);
    gl.uniformMatrix4fv(locations.u_projection_matrix, false, projection.mainMatrix);
    gl.uniformMatrix4fv(locations.u_projection_fallback_matrix, false, projection.fallbackMatrix);
    gl.uniform4fv(locations.u_projection_clipping_plane, projection.clippingPlane);
    gl.uniform4fv(locations.u_projection_tile_origin, projection.tileOrigin);
    gl.uniform2fv(locations.u_projection_tile_origin_position, projection.tileOriginPosition);
    gl.uniform1f(locations.u_projection_transition, projection.projectionTransition);
    gl.uniform4fv(locations.u_projection_tile_mercator_coords, projection.tileMercatorCoords);
    gl.bindVertexArray(mesh.vao);
    gl.drawElements(gl.TRIANGLES, mesh.count, gl.UNSIGNED_SHORT, 0);
}

const tileKey = ({ x, y, z }) => `${z}/${y}/${x}`;

export class SolarLighting {
    constructor(map, createTileMesh, beforeLayer, onLightsVisible) {
        this.map = map;
        this.createTileMesh = createTileMesh;
        this.onLightsVisible = onLightsVisible;
        this.programs = new Map();
        this.meshes = new Map();
        this.tiles = new Map();
        this.opacity = 0;
        this.target = 0;
        this.sun = sunDirection(Date.now());
        this.rootTile = { x: 0, y: 0, z: 0 };
        this.layer = {
            id: 'solar-lighting', type: 'custom', renderingMode: '2d',
            render: (gl, args) => this.render(gl, args),
            onRemove: (_, gl) => this.release(gl)
        };
        map.addLayer(this.layer, beforeLayer);
    }

    update(visible, time, reducedMotion) {
        const target = Number(visible);
        if (visible && time !== this.time) {
            this.time = time;
            this.sun = sunDirection(time);
            this.map.triggerRepaint();
        }
        if (target === this.target) return;
        this.target = target;
        this.fadeFrom = this.opacity;
        this.fadeStart = performance.now();
        this.fadeDuration = reducedMotion ? 0 : 420;
        this.map.triggerRepaint();
    }

    getMesh(gl, tile, polar) {
        const north = polar && tile.y === 0;
        const south = polar && tile.y === 2 ** tile.z - 1;
        const granularity = Math.max(4, 64 >> tile.z);
        const key = `${granularity}:${north}:${south}`;
        if (this.meshes.has(key)) return this.meshes.get(key);
        const { vertices, indices } = this.createTileMesh({ granularity, extendToNorthPole: north, extendToSouthPole: south }, '16bit');
        const vao = gl.createVertexArray();
        const vertex = gl.createBuffer(), index = gl.createBuffer();
        gl.bindVertexArray(vao);
        gl.bindBuffer(gl.ARRAY_BUFFER, vertex);
        gl.bufferData(gl.ARRAY_BUFFER, vertices, gl.STATIC_DRAW);
        gl.enableVertexAttribArray(0);
        gl.vertexAttribPointer(0, 2, gl.SHORT, false, 0, 0);
        gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, index);
        gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, indices, gl.STATIC_DRAW);
        const mesh = { vao, vertex, index, count: indices.byteLength / Uint16Array.BYTES_PER_ELEMENT };
        this.meshes.set(key, mesh);
        return mesh;
    }

    requestTile(tile, now) {
        const key = tileKey(tile);
        const existing = this.tiles.get(key);
        if (existing?.controller || existing?.image || existing?.texture || existing?.retryAt > now) return;
        const controller = new AbortController();
        const entry = { controller, lastUsed: now };
        this.tiles.set(key, entry);
        const url = `https://gibs.earthdata.nasa.gov/wmts/epsg3857/best/VIIRS_Night_Lights/default/2016-01-01/GoogleMapsCompatible_Level8/${key}.png`;
        fetch(url, { signal: controller.signal })
            .then(response => {
                if (!response.ok) throw new Error(`VIIRS HTTP ${response.status}`);
                return response.blob();
            })
            .then(blob => createImageBitmap(blob, { premultiplyAlpha: 'premultiply' }))
            .then(image => {
                if (this.tiles.get(key) !== entry) { image.close(); return; }
                entry.image = image;
                this.map.triggerRepaint();
            })
            .catch(() => { entry.retryAt = performance.now() + 60000; })
            .finally(() => { entry.controller = null; });
    }

    getLights(gl, tile, now) {
        for (let z = tile.z; z >= 0; z--) {
            const scale = 2 ** (tile.z - z);
            const x = Math.floor(tile.x / scale), y = Math.floor(tile.y / scale);
            const entry = this.tiles.get(tileKey({ x, y, z }));
            if (!entry?.image && !entry?.texture) continue;
            if (!entry.texture) {
                entry.texture = this.createTexture(gl, gl.LINEAR);
                gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, entry.image);
                entry.image.close();
                entry.image = null;
            }
            entry.lastUsed = now;
            return { texture: entry.texture, bounds: [tile.x / scale - x, tile.y / scale - y, 1 / scale, 1 / scale] };
        }
        return null;
    }

    createTexture(gl, filter) {
        const texture = gl.createTexture();
        gl.bindTexture(gl.TEXTURE_2D, texture);
        gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, filter);
        gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, filter);
        gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
        gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
        return texture;
    }

    render(gl, args) {
        if (this.opacity !== this.target) {
            const t = this.fadeDuration ? Math.min(1, (performance.now() - this.fadeStart) / this.fadeDuration) : 1;
            this.opacity = t === 1 ? this.target : this.fadeFrom + (this.target - this.fadeFrom) * t * t * (3 - 2 * t);
            if (t < 1) this.map.triggerRepaint();
        }
        if (this.opacity === 0) {
            if (this.lightsVisible) this.onLightsVisible(this.lightsVisible = false);
            return;
        }
        const variant = args.shaderData.variantName;
        if (!this.programs.has(variant)) this.programs.set(variant, createProgram(gl, args.shaderData));
        const { program, locations } = this.programs.get(variant);
        gl.useProgram(program);
        gl.disable(gl.CULL_FACE);
        gl.disable(gl.DEPTH_TEST);
        gl.disable(gl.STENCIL_TEST);
        gl.enable(gl.BLEND);
        gl.blendFunc(gl.ONE, gl.ONE_MINUS_SRC_ALPHA);
        gl.activeTexture(gl.TEXTURE0);
        if (!this.paletteTexture) {
            this.paletteTexture = this.createTexture(gl, gl.NEAREST);
            gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA32F, paletteSize, 1, 0, gl.RGBA, gl.FLOAT, palette);
        }
        gl.bindTexture(gl.TEXTURE_2D, this.paletteTexture);
        gl.uniform1i(locations.u_texture, 0);
        gl.uniform1f(locations.u_opacity, this.opacity);
        gl.uniform3fv(locations.u_sun, this.sun);
        gl.uniform4f(locations.u_light_bounds, 0, 0, 0, 0);
        drawTile(gl, args, locations, this.rootTile, this.getMesh(gl, this.rootTile, variant === 'globe'));

        const now = performance.now();
        const tiles = this.map.coveringTiles({ tileSize: 512, maxzoom: nightLightsMaxZoom })
            .map(({ canonical, wrap }) => ({ x: canonical.x, y: canonical.y, z: canonical.z, wrap }));
        if (this.target) {
            this.requestTile(this.rootTile, now);
            let pending = Array.from(this.tiles.values()).filter(entry => entry.controller).length;
            for (const tile of tiles) {
                if (pending >= 12) break;
                const entry = this.tiles.get(tileKey(tile));
                if (!entry || (!entry.controller && !entry.image && !entry.texture && entry.retryAt <= now)) {
                    this.requestTile(tile, now);
                    pending++;
                }
            }
        }
        // Screen blend into the existing map color and keep its original coverage.
        gl.blendFuncSeparate(gl.DST_ALPHA, gl.ONE_MINUS_SRC_COLOR, gl.ZERO, gl.ONE);
        let lightsVisible = false;
        for (const tile of tiles) {
            const lights = this.getLights(gl, tile, now);
            if (!lights) continue;
            lightsVisible = true;
            gl.bindTexture(gl.TEXTURE_2D, lights.texture);
            gl.uniform4fv(locations.u_light_bounds, lights.bounds);
            drawTile(gl, args, locations, tile, this.getMesh(gl, tile, false));
        }
        gl.bindVertexArray(null);
        if (lightsVisible !== this.lightsVisible) this.onLightsVisible(this.lightsVisible = lightsVisible);
        if (this.tiles.size > maxCachedTiles) {
            const expired = Array.from(this.tiles).filter(([key, entry]) => key !== '0/0/0' && !entry.controller && entry.lastUsed !== now);
            expired.sort((a, b) => a[1].lastUsed - b[1].lastUsed);
            for (const [key, entry] of expired.slice(0, this.tiles.size - maxCachedTiles)) {
                entry.image?.close();
                gl.deleteTexture(entry.texture ?? null);
                this.tiles.delete(key);
            }
        }
    }

    release(gl) {
        gl.deleteTexture(this.paletteTexture ?? null);
        this.paletteTexture = null;
        for (const { program } of this.programs.values()) gl.deleteProgram(program);
        this.programs.clear();
        for (const { vao, vertex, index } of this.meshes.values()) {
            gl.deleteVertexArray(vao);
            gl.deleteBuffer(vertex);
            gl.deleteBuffer(index);
        }
        this.meshes.clear();
        for (const entry of this.tiles.values()) {
            entry.controller?.abort();
            entry.image?.close();
            gl.deleteTexture(entry.texture ?? null);
        }
        this.tiles.clear();
        if (this.lightsVisible) this.onLightsVisible(this.lightsVisible = false);
    }
}
