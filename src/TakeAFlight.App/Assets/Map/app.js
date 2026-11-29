import * as maplibregl from './maplibre-gl.mjs';

const map = new maplibregl.Map({
    container: 'map',
    style: 'https://tiles.openfreemap.org/styles/liberty',
    center: [110, 20],
    zoom: 0.68,
    minZoom: 0.6,
    maxZoom: 18,
    attributionControl: false,
    fadeDuration: 0,
    dragRotate: false,
    pitchWithRotate: false,
    touchPitch: false,
    renderWorldCopies: false
});

const projection = {
    type: ['interpolate', ['linear'], ['zoom'], 2.8, 'globe', 5.2, 'mercator']
};
const homeZoom = 3.8;
const maxAmbientRoutes = 100;
const ambientPoolSize = 100;
const ambientSpawnInterval = 90;
const ambientDrawDuration = 1100;
const ambientPlaneDelay = 280;
const ambientFlightDuration = 140000;
const ambientRouteSegments = 24;
const ambientPoolRefreshInterval = 45000;
const ambientMinTakeoffInterval = 4500;
const ambientTakeoffJitter = 6500;
const ambientInitialTakeoffJitter = 5000;
const ambientRespawnDelay = 2200;
const ambientRespawnJitter = 3800;
const ambientCullInterval = 600;

let latestState = null;
let selectedKey = '';
let displayedProgress = 0;
let targetProgress = 0;
let lastFrame = performance.now();
let lastAmbientUpdate = 0;
let lastAmbientLineUpdate = 0;
let lastAmbientPlaneUpdate = 0;
let lastAmbientCull = 0;
let lastPlaneUpdate = 0;
let lastRenderedSelectedProgress = -1;
let lastInteraction = performance.now();
let currentStyleDark = false;
let hasAnnouncedReady = false;
let appliedThemeKey = '';
let introStarted = false;
let introActive = false;
let activeAmbient = [];
let ambientRoutePool = [];
let ambientCursor = 0;
let nextAmbientSpawnAt = 0;
let nextAmbientPoolRefreshAt = 0;
let ambientLinesDirty = true;
let ambientPlanesDirty = true;
let introFallbackTimer = 0;
let worldAirportFeatures = null;
let worldAirportRecords = null;
let routeAdjacency = null;
let airportPopup = null;

function post(type, message = '') {
    window.chrome?.webkit?.messageHandlers?.webview?.postMessage({ type, message });
    window.chrome?.webview?.postMessage({ type, message });
}

function clamp(value, minimum = 0, maximum = 1) {
    return Math.max(minimum, Math.min(maximum, value));
}

function featureLine(coordinates, properties = {}) {
    return {
        type: 'Feature',
        properties,
        geometry: { type: 'LineString', coordinates }
    };
}

function featurePoint(coordinates, properties = {}) {
    return {
        type: 'Feature',
        properties,
        geometry: { type: 'Point', coordinates }
    };
}

function collection(features) {
    return { type: 'FeatureCollection', features };
}

function positionOnRoute(route, progress) {
    if (!route?.length) return [0, 0];
    const scaled = clamp(progress) * (route.length - 1);
    const index = Math.min(route.length - 2, Math.floor(scaled));
    const amount = scaled - index;
    const first = route[index];
    const second = route[index + 1];
    return [
        first[0] + (second[0] - first[0]) * amount,
        first[1] + (second[1] - first[1]) * amount
    ];
}

function partialRoute(route, progress) {
    if (progress >= 1) return route;
    const scaled = clamp(progress) * (route.length - 1);
    const index = Math.floor(scaled);
    const points = route.slice(0, index + 1);
    if (scaled - index > 0.001) points.push(positionOnRoute(route, progress));
    if (points.length < 2) points.push(points[0]);
    return points;
}

function bearingBetween(first, second) {
    const latitude1 = first[1] * Math.PI / 180;
    const latitude2 = second[1] * Math.PI / 180;
    const deltaLongitude = (second[0] - first[0]) * Math.PI / 180;
    const y = Math.sin(deltaLongitude) * Math.cos(latitude2);
    const x = Math.cos(latitude1) * Math.sin(latitude2) -
        Math.sin(latitude1) * Math.cos(latitude2) * Math.cos(deltaLongitude);
    return Math.atan2(y, x) * 180 / Math.PI;
}

function planeFeature(route, progress, opacity = 1) {
    const position = positionOnRoute(route, progress);
    const next = positionOnRoute(route, Math.min(1, progress + 0.002));
    return featurePoint(position, { bearing: bearingBetween(position, next), opacity });
}

function createPlaneSdf() {
    const size = 96;
    const scale = size / 128;
    const polygon = [
        [64, 8], [69, 18], [69, 48], [106, 70], [106, 80],
        [69, 64], [69, 92], [86, 102], [86, 110], [64, 102],
        [42, 110], [42, 102], [59, 92], [59, 64], [22, 80],
        [22, 70], [59, 48], [59, 18]
    ];
    const data = new Uint8Array(size * size * 4);
    const segmentDistance = (x, y, first, second) => {
        const dx = second[0] - first[0];
        const dy = second[1] - first[1];
        const amount = clamp(((x - first[0]) * dx + (y - first[1]) * dy) / (dx * dx + dy * dy));
        return Math.hypot(x - first[0] - amount * dx, y - first[1] - amount * dy);
    };
    for (let y = 0; y < size; y++) {
        for (let x = 0; x < size; x++) {
            const px = (x + 0.5) / scale;
            const py = (y + 0.5) / scale;
            let inside = false;
            let distance = Infinity;
            for (let i = 0, j = polygon.length - 1; i < polygon.length; j = i++) {
                const first = polygon[i];
                const second = polygon[j];
                if ((first[1] > py) !== (second[1] > py) &&
                    px < (second[0] - first[0]) * (py - first[1]) / (second[1] - first[1]) + first[0]) {
                    inside = !inside;
                }
                distance = Math.min(distance, segmentDistance(px, py, first, second));
            }
            const signedDistance = inside ? distance : -distance;
            const alpha = Math.round(clamp(0.5 + signedDistance / 16) * 255);
            const offset = (y * size + x) * 4;
            data[offset] = 255;
            data[offset + 1] = 255;
            data[offset + 2] = 255;
            data[offset + 3] = alpha;
        }
    }
    return { width: size, height: size, data };
}

function addPlaneImage() {
    if (map.hasImage('flight-plane')) return;
    map.addImage('flight-plane', createPlaneSdf(), { sdf: true });
}

function addSourcesAndLayers() {
    map.setProjection(projection);
    applyViewportPadding();
    addPlaneImage();
    map.addSource('ambient-routes', { type: 'geojson', data: collection([]) });
    map.addSource('ambient-planes', { type: 'geojson', data: collection([]) });
    map.addSource('selected-route', { type: 'geojson', data: collection([]) });
    map.addSource('traveled-route', { type: 'geojson', data: collection([]) });
    map.addSource('route-airports', { type: 'geojson', data: collection([]) });
    map.addSource('flight-plane', { type: 'geojson', data: collection([]) });
    map.addSource('world-airports', {
        type: 'geojson',
        data: collection([])
    });

    map.addLayer({
        id: 'airport-route-point',
        type: 'circle',
        source: 'world-airports',
        minzoom: 4.5,
        filter: ['==', ['get', 'hasRoutes'], 1],
        paint: {
            'circle-color': '#4f9f96',
            'circle-radius': ['interpolate', ['linear'], ['zoom'], 4.5, 2.2, 10, 3.4],
            'circle-opacity': 0.9,
            'circle-stroke-color': '#ffffff',
            'circle-stroke-width': 0.8
        }
    });
    map.addLayer({
        id: 'airport-local-point',
        type: 'circle',
        source: 'world-airports',
        minzoom: 8,
        filter: ['==', ['get', 'hasRoutes'], 0],
        paint: {
            'circle-color': '#4f9f96',
            'circle-radius': ['interpolate', ['linear'], ['zoom'], 8, 1.8, 14, 3],
            'circle-opacity': 0.72,
            'circle-stroke-color': '#ffffff',
            'circle-stroke-width': 0.7
        }
    });
    map.addLayer({
        id: 'ambient-route',
        type: 'line',
        source: 'ambient-routes',
        layout: { 'line-cap': 'round', visibility: 'visible' },
        paint: {
            'line-color': '#4f9f96',
            'line-width': ['interpolate', ['linear'], ['zoom'], 1, 0.9, 6, 1.6],
            'line-opacity': ['get', 'opacity']
        }
    });
    map.addLayer({
        id: 'ambient-plane',
        type: 'symbol',
        source: 'ambient-planes',
        layout: {
            visibility: 'visible',
            'icon-image': 'flight-plane',
            'icon-size': 0.32,
            'icon-allow-overlap': true,
            'icon-ignore-placement': true,
            'icon-rotation-alignment': 'map',
            'icon-rotate': ['get', 'bearing']
        },
        paint: {
            'icon-color': '#4f9f96',
            'icon-opacity': ['get', 'opacity']
        }
    });
    map.addLayer({
        id: 'selected-route',
        type: 'line',
        source: 'selected-route',
        layout: { 'line-cap': 'round', 'line-join': 'round' },
        paint: {
            'line-color': '#168c7c',
            'line-width': ['interpolate', ['linear'], ['zoom'], 2, 1.1, 8, 2.4],
            'line-opacity': 0.72,
            'line-dasharray': [2, 2]
        }
    });
    map.addLayer({
        id: 'traveled-route',
        type: 'line',
        source: 'traveled-route',
        layout: { 'line-cap': 'round', 'line-join': 'round' },
        paint: {
            'line-color': '#b97b25',
            'line-width': ['interpolate', ['linear'], ['zoom'], 2, 1.8, 8, 3.2],
            'line-opacity': 0.96
        }
    });
    map.addLayer({
        id: 'route-airport',
        type: 'circle',
        source: 'route-airports',
        paint: {
            'circle-radius': ['interpolate', ['linear'], ['zoom'], 2, 3, 8, 5],
            'circle-color': ['get', 'color'],
            'circle-stroke-color': '#ffffff',
            'circle-stroke-width': 1.5
        }
    });
    map.addLayer({
        id: 'flight-plane',
        type: 'symbol',
        source: 'flight-plane',
        layout: {
            'icon-image': 'flight-plane',
            'icon-size': ['interpolate', ['linear'], ['zoom'], 2, 0.34, 8, 0.48],
            'icon-allow-overlap': true,
            'icon-ignore-placement': true,
            'icon-rotation-alignment': 'map',
            'icon-rotate': ['get', 'bearing']
        },
        paint: { 'icon-color': '#168c7c' }
    });
    applyTheme(latestState?.theme);
}

async function loadWorldAirports() {
    try {
        if (!worldAirportFeatures) {
            const response = await fetch('./world-airports-map.json');
            if (!response.ok) throw new Error(`Airport data request failed: ${response.status}`);
            const data = await response.json();
            worldAirportRecords = data.airports.map(airport => ({
                latitude: airport[0],
                longitude: airport[1],
                ident: airport[2],
                iata: airport[3],
                icao: airport[4],
                name: airport[5],
                type: airport[6],
                country: airport[7],
                hasRoutes: airport[8] === 1
            }));
            worldAirportFeatures = collection(worldAirportRecords.map(airport => featurePoint([airport.longitude, airport.latitude], {
                ident: airport.ident,
                iata: airport.iata,
                icao: airport.icao,
                name: airport.name,
                type: airport.type,
                country: airport.country,
                hasRoutes: airport.hasRoutes ? 1 : 0
            })));
        }
        map.getSource('world-airports')?.setData(worldAirportFeatures);
    } catch (error) {
        post('error', error?.message || 'Airport data is unavailable');
    }
}

async function loadWorldRoutes() {
    try {
        const response = await fetch('./world-routes-map.json');
        if (!response.ok) throw new Error(`Route data request failed: ${response.status}`);
        const data = await response.json();
        routeAdjacency = new Map();
        const addRoute = ident => {
            if (!routeAdjacency.has(ident)) routeAdjacency.set(ident, { routes: [], totalWeight: 0 });
            return routeAdjacency.get(ident);
        };
        for (const raw of data.routes) {
            const first = [raw[1], raw[0]];
            const second = [raw[3], raw[2]];
            const route = {
                key: raw[8],
                origin: raw[4],
                destination: raw[5],
                first,
                second,
                frequency: raw[6],
                weight: raw[7],
                distanceKm: routeDistanceKm([first, second]),
                geometryCache: {}
            };
            const origin = addRoute(route.origin);
            const destination = addRoute(route.destination);
            origin.routes.push(route);
            destination.routes.push(route);
            origin.totalWeight += route.weight;
            destination.totalWeight += route.weight;
        }
        nextAmbientPoolRefreshAt = 0;
        if (latestState && !latestState.selected && !introActive) beginAmbientCycle();
    } catch (error) {
        post('error', error?.message || 'Route data is unavailable');
    }
}

function applyTheme(theme) {
    if (!theme || !map.isStyleLoaded()) return;
    const themeKey = JSON.stringify(theme);
    if (themeKey === appliedThemeKey) return;
    appliedThemeKey = themeKey;
    const setPaint = (id, property, value) => {
        if (map.getLayer(id)) map.setPaintProperty(id, property, value);
    };
    setPaint('background', 'background-color', theme.background);
    setPaint('water', 'fill-color', theme.water);
    ['park', 'landuse_park', 'landuse_residential', 'landcover_wood', 'landcover_grass', 'landcover_ice', 'landcover_wetland', 'landuse_pitch', 'landuse_cemetery', 'landuse_hospital', 'landuse_school'].forEach(id => {
        setPaint(id, 'fill-color', theme.land);
    });
    ['boundary_2', 'boundary_3', 'boundary_state', 'boundary_country_z0-4', 'boundary_country_z5-'].forEach(id => {
        setPaint(id, 'line-color', theme.border);
    });
    setPaint('airport-route-point', 'circle-color', theme.accent);
    setPaint('airport-local-point', 'circle-color', theme.accent);
    setPaint('ambient-route', 'line-color', theme.accent);
    setPaint('ambient-plane', 'icon-color', theme.accent);
    setPaint('selected-route', 'line-color', theme.accent);
    setPaint('traveled-route', 'line-color', theme.gold);
    setPaint('flight-plane', 'icon-color', theme.accent);
    for (const layer of map.getStyle().layers) {
        if (layer.type !== 'symbol' || layer.id.startsWith('flight-') || layer.id.startsWith('ambient-')) continue;
        try {
            map.setPaintProperty(layer.id, 'text-color', theme.text);
            map.setPaintProperty(layer.id, 'text-halo-color', theme.background);
        } catch {
        }
    }
}

function updateSelected(state) {
    const selected = state.selected;
    const hasSelected = Boolean(selected?.route?.length);
    const selectedVisibility = hasSelected ? 'visible' : 'none';
    map.setLayoutProperty('ambient-route', 'visibility', hasSelected ? 'none' : 'visible');
    map.setLayoutProperty('ambient-plane', 'visibility', hasSelected ? 'none' : 'visible');
    map.setLayoutProperty('airport-route-point', 'visibility', hasSelected ? 'none' : 'visible');
    map.setLayoutProperty('airport-local-point', 'visibility', hasSelected ? 'none' : 'visible');
    ['selected-route', 'traveled-route', 'route-airport', 'flight-plane'].forEach(id => {
        map.setLayoutProperty(id, 'visibility', selectedVisibility);
    });
    if (!hasSelected) {
        if (selectedKey) {
            map.getSource('selected-route')?.setData(collection([]));
            map.getSource('traveled-route')?.setData(collection([]));
            map.getSource('route-airports')?.setData(collection([]));
            map.getSource('flight-plane')?.setData(collection([]));
            selectedKey = '';
            displayedProgress = 0;
            targetProgress = 0;
            lastRenderedSelectedProgress = -1;
        }
        return;
    }
    const route = selected.route;
    targetProgress = state.progress;
    if (selectedKey !== state.selectedKey) {
        selectedKey = state.selectedKey;
        displayedProgress = targetProgress;
        lastRenderedSelectedProgress = -1;
        map.getSource('selected-route')?.setData(collection([featureLine(route)]));
        map.getSource('route-airports')?.setData(collection([
            featurePoint(route[0], { color: state.theme.accent }),
            featurePoint(route[route.length - 1], { color: state.theme.gold })
        ]));
        const bounds = route.reduce((result, point) => result.extend(point), new maplibregl.LngLatBounds(route[0], route[0]));
        map.fitBounds(bounds, {
            padding: { top: 96, right: 76, bottom: 64, left: 76 },
            maxZoom: 8.5,
            duration: state.reducedMotion ? 0 : 1500,
            pitch: 0,
            bearing: 0
        });
    }
    updatePlane(displayedProgress, route);
}

function updatePlane(progress, route = latestState?.selected?.route) {
    if (!route?.length || Math.abs(progress - lastRenderedSelectedProgress) < 0.00005) return;
    lastRenderedSelectedProgress = progress;
    map.getSource('traveled-route')?.setData(collection([featureLine(partialRoute(route, progress))]));
    map.getSource('flight-plane')?.setData(collection([planeFeature(route, progress)]));
}

function clearAmbient() {
    activeAmbient = [];
    ambientRoutePool = [];
    ambientCursor = 0;
    nextAmbientSpawnAt = 0;
    nextAmbientPoolRefreshAt = 0;
    ambientLinesDirty = true;
    ambientPlanesDirty = true;
    map.getSource('ambient-routes')?.setData(collection([]));
    map.getSource('ambient-planes')?.setData(collection([]));
}

function normalizedLongitude(longitude, west) {
    return ((longitude - west + 540) % 360) - 180;
}

function segmentIntersectsViewport(first, second, west, east, south, north) {
    const width = east >= west ? east - west : 360 - west + east;
    let x1 = normalizedLongitude(first[0], west);
    let x2 = normalizedLongitude(second[0], west);
    if (x2 - x1 > 180) x2 -= 360;
    if (x1 - x2 > 180) x2 += 360;
    const y1 = first[1];
    const y2 = second[1];
    const dx = x2 - x1;
    const dy = y2 - y1;
    const p = [-dx, dx, -dy, dy];
    const q = [x1, width - x1, y1 - south, north - y1];
    let minimum = 0;
    let maximum = 1;
    for (let i = 0; i < 4; i++) {
        if (p[i] === 0) {
            if (q[i] < 0) return false;
            continue;
        }
        const amount = q[i] / p[i];
        if (p[i] < 0) minimum = Math.max(minimum, amount);
        else maximum = Math.min(maximum, amount);
        if (minimum > maximum) return false;
    }
    return true;
}

function routeInViewport(route, bounds = map.getBounds()) {
    if (!route?.length) return false;
    const west = bounds.getWest();
    const east = bounds.getEast();
    const south = bounds.getSouth();
    const north = bounds.getNorth();
    const width = east >= west ? east - west : 360 - west + east;
    for (const [longitude, latitude] of route) {
        const x = normalizedLongitude(longitude, west);
        if (x >= 0 && x <= width && latitude >= south && latitude <= north) return true;
    }
    for (let i = 1; i < route.length; i++) {
        if (segmentIntersectsViewport(route[i - 1], route[i], west, east, south, north)) return true;
    }
    return false;
}

function ambientRouteKey(item) {
    return item.key || ambientRouteKeyFromCoordinates(item.route);
}

function ambientRouteKeyFromCoordinates(route) {
    const first = route[0];
    const last = route[route.length - 1];
    return `${first[0]},${first[1]}>${last[0]},${last[1]}`;
}

function greatCircleRoute(first, second, segments = ambientRouteSegments) {
    const toVector = point => {
        const latitude = point[1] * Math.PI / 180;
        const longitude = point[0] * Math.PI / 180;
        return [
            Math.cos(latitude) * Math.cos(longitude),
            Math.cos(latitude) * Math.sin(longitude),
            Math.sin(latitude)
        ];
    };
    const firstVector = toVector(first);
    const secondVector = toVector(second);
    const dot = clamp(firstVector.reduce((sum, value, index) => sum + value * secondVector[index], 0), -1, 1);
    const omega = Math.acos(dot);
    if (omega < 0.000001) return Array.from({ length: segments + 1 }, () => [first[0], first[1]]);
    const sine = Math.sin(omega);
    const points = Array.from({ length: segments + 1 }, (_, index) => {
        const amount = index / segments;
        const firstWeight = Math.sin((1 - amount) * omega) / sine;
        const secondWeight = Math.sin(amount * omega) / sine;
        const vector = firstVector.map((value, component) => value * firstWeight + secondVector[component] * secondWeight);
        return [
            Math.atan2(vector[1], vector[0]) * 180 / Math.PI,
            Math.atan2(vector[2], Math.hypot(vector[0], vector[1])) * 180 / Math.PI
        ];
    });
    for (let index = 1; index < points.length; index++) {
        while (points[index][0] - points[index - 1][0] > 180) points[index][0] -= 360;
        while (points[index][0] - points[index - 1][0] < -180) points[index][0] += 360;
    }
    return points;
}

function routeDistanceKm(route) {
    const first = route[0];
    const last = route[route.length - 1];
    const latitude1 = first[1] * Math.PI / 180;
    const latitude2 = last[1] * Math.PI / 180;
    const deltaLatitude = latitude2 - latitude1;
    const deltaLongitude = (last[0] - first[0]) * Math.PI / 180;
    const value = Math.sin(deltaLatitude / 2) ** 2 +
        Math.cos(latitude1) * Math.cos(latitude2) * Math.sin(deltaLongitude / 2) ** 2;
    return 6371 * 2 * Math.atan2(Math.sqrt(value), Math.sqrt(1 - value));
}

function chooseAmbientPlaneCount(distanceKm) {
    const maximum = clamp(1 + Math.floor(distanceKm / 2200), 1, 4);
    const weights = [0.52, 0.28, 0.14, 0.06];
    let value = Math.random();
    for (let count = 1; count <= maximum; count++) {
        value -= weights[count - 1];
        if (value <= 0) return count;
    }
    return maximum;
}

function pointInViewport(airport, bounds) {
    const west = bounds.getWest();
    const east = bounds.getEast();
    const width = east >= west ? east - west : 360 - west + east;
    const x = normalizedLongitude(airport.longitude, west);
    return x >= 0 && x <= width && airport.latitude >= bounds.getSouth() && airport.latitude <= bounds.getNorth();
}

function sampleVisibleAirports(bounds) {
    const selected = [];
    let seen = 0;
    for (const airport of worldAirportRecords) {
        if (!airport.hasRoutes || !pointInViewport(airport, bounds)) continue;
        seen++;
        if (selected.length < ambientPoolSize) {
            selected.push(airport);
            continue;
        }
        const index = Math.floor(Math.random() * seen);
        if (index < ambientPoolSize) selected[index] = airport;
    }
    return selected;
}

function chooseWeightedRoute(ident, excludedKeys) {
    const entry = routeAdjacency.get(ident);
    if (!entry) return null;
    let totalWeight = entry.totalWeight;
    for (const route of entry.routes) {
        if (excludedKeys.has(route.key)) totalWeight -= route.weight;
    }
    if (totalWeight <= 0) return null;
    let value = Math.random() * totalWeight;
    for (const route of entry.routes) {
        if (excludedKeys.has(route.key)) continue;
        value -= route.weight;
        if (value <= 0) return route;
    }
    return entry.routes.find(route => !excludedKeys.has(route.key)) ?? null;
}

function orientedRouteGeometry(route, departureIdent) {
    const reverse = departureIdent !== route.origin;
    const cacheKey = reverse ? 'reverse' : 'forward';
    route.geometryCache[cacheKey] ??= greatCircleRoute(
        reverse ? route.second : route.first,
        reverse ? route.first : route.second);
    return route.geometryCache[cacheKey];
}

function rebuildAmbientRoutePool() {
    const now = performance.now();
    if (!worldAirportRecords || !routeAdjacency) {
        ambientRoutePool = [];
        nextAmbientPoolRefreshAt = now + 1000;
        return;
    }
    const bounds = map.getBounds();
    const airports = sampleVisibleAirports(bounds);
    const keys = new Set();
    const pool = [];
    for (const airport of airports) {
        const route = chooseWeightedRoute(airport.ident, keys);
        if (!route) continue;
        keys.add(route.key);
        pool.push({
            key: route.key,
            route: orientedRouteGeometry(route, airport.ident),
            distanceKm: route.distanceKm,
            frequency: route.frequency,
            weight: route.weight,
            departure: airport.ident
        });
    }
    ambientRoutePool = pool;
    ambientCursor = 0;
    nextAmbientPoolRefreshAt = now + ambientPoolRefreshInterval;
}

function spawnAmbientRoute(now) {
    if (!ambientRoutePool.length || activeAmbient.length >= maxAmbientRoutes) return false;
    const activeKeys = new Set(activeAmbient.map(item => item.key));
    const reducedMotion = latestState.reducedMotion;
    for (let attempt = 0; attempt < ambientRoutePool.length; attempt++) {
        const item = ambientRoutePool[ambientCursor % ambientRoutePool.length];
        ambientCursor++;
        const key = ambientRouteKey(item);
        if (activeKeys.has(key) || !routeInViewport(item.route)) continue;
        const distanceKm = item.distanceKm || routeDistanceKm(item.route);
        const planeCount = chooseAmbientPlaneCount(distanceKm);
        const planeAt = now + (reducedMotion ? 0 : ambientDrawDuration + ambientPlaneDelay);
        activeAmbient.push({
            key,
            route: item.route,
            startAt: now,
            duration: reducedMotion ? 0 : ambientDrawDuration,
            maxPlanes: planeCount,
            planes: reducedMotion ? Array.from({ length: planeCount }, () => ({
                startAt: now - Math.random() * ambientFlightDuration,
                duration: ambientFlightDuration
            })) : [],
            lastTakeoffAt: -Infinity,
            nextTakeoffAt: reducedMotion ? Infinity : planeAt + Math.random() * ambientInitialTakeoffJitter
        });
        ambientLinesDirty = true;
        ambientPlanesDirty = true;
        return true;
    }
    return false;
}

function beginAmbientCycle() {
    if (!latestState || latestState.selected || introActive) return;
    if (!map.getSource('ambient-routes')) return;
    rebuildAmbientRoutePool();
    nextAmbientSpawnAt = 0;
    updateAmbient(performance.now(), true);
}

function updateAmbientTakeoffs(item, now) {
    if (latestState.reducedMotion) return false;
    const previousCount = item.planes.length;
    item.planes = item.planes.filter(plane => now - plane.startAt < plane.duration * 1.08);
    if (item.planes.length < previousCount) {
        const earliest = Math.max(
            now + ambientRespawnDelay + Math.random() * ambientRespawnJitter,
            item.lastTakeoffAt + ambientMinTakeoffInterval);
        item.nextTakeoffAt = earliest;
    }
    if (item.planes.length >= item.maxPlanes || now < item.nextTakeoffAt)
        return item.planes.length !== previousCount;

    const takeoffAt = Math.max(now, item.lastTakeoffAt + ambientMinTakeoffInterval);
    item.planes.push({ startAt: takeoffAt, duration: ambientFlightDuration });
    item.lastTakeoffAt = takeoffAt;
    item.nextTakeoffAt = takeoffAt + ambientMinTakeoffInterval + Math.random() * ambientTakeoffJitter;
    return true;
}

function updateAmbient(now, force = false) {
    if (!latestState || latestState.selected || introActive) return;
    if (!map.getSource('ambient-routes') || !routeAdjacency || !worldAirportRecords) return;
    if (force || now - lastAmbientCull >= ambientCullInterval) {
        const bounds = map.getBounds();
        const previousCount = activeAmbient.length;
        activeAmbient = activeAmbient.filter(item => routeInViewport(item.route, bounds));
        if (activeAmbient.length !== previousCount) {
            ambientLinesDirty = true;
            ambientPlanesDirty = true;
        }
        lastAmbientCull = now;
    }
    if (!ambientRoutePool.length || now >= nextAmbientPoolRefreshAt)
        rebuildAmbientRoutePool();
    while (activeAmbient.length < maxAmbientRoutes && now >= nextAmbientSpawnAt) {
        if (!spawnAmbientRoute(now)) {
            nextAmbientSpawnAt = now + 500;
            break;
        }
        nextAmbientSpawnAt = now + (latestState.reducedMotion ? 0 : ambientSpawnInterval);
    }
    const linesAnimating = activeAmbient.some(item =>
        item.duration > 0 && now < item.startAt + item.duration + 120);
    if (ambientLinesDirty || (linesAnimating && (force || now - lastAmbientLineUpdate > 33))) {
        const lineFeatures = [];
        for (const item of activeAmbient) {
            const elapsed = now - item.startAt;
            const progress = item.duration === 0 ? 1 : clamp(elapsed / item.duration);
            if (progress <= 0) continue;
            const eased = 1 - Math.pow(1 - progress, 3);
            const opacity = 0.34 * (item.duration === 0 ? 1 : clamp(elapsed / 350));
            lineFeatures.push(featureLine(partialRoute(item.route, eased), { opacity }));
        }
        map.getSource('ambient-routes')?.setData(collection(lineFeatures));
        ambientLinesDirty = false;
        lastAmbientLineUpdate = now;
    }
    let planesChanged = false;
    for (const item of activeAmbient)
        planesChanged = updateAmbientTakeoffs(item, now) || planesChanged;
    if (planesChanged)
        ambientPlanesDirty = true;

    const hasPlanes = activeAmbient.some(item => item.planes.some(plane => now >= plane.startAt));
    if (ambientPlanesDirty || (hasPlanes && (force || now - lastAmbientPlaneUpdate > 33))) {
        const planeFeatures = [];
        for (const item of activeAmbient) {
            for (const plane of item.planes) {
                if (now < plane.startAt) continue;
                const rawProgress = (now - plane.startAt) / plane.duration;
                if (rawProgress >= 1.08) continue;
                if (latestState.reducedMotion) {
                    planeFeatures.push(planeFeature(item.route, (plane.startAt / ambientFlightDuration) % 1, 0.92));
                    continue;
                }
                const progress = clamp(rawProgress);
                const eased = progress * progress * progress * (progress * (progress * 6 - 15) + 10);
                const opacity = 0.92 * clamp(progress / 0.035) * clamp((1.02 - rawProgress) / 0.08);
                planeFeatures.push(planeFeature(item.route, eased, opacity));
            }
        }
        map.getSource('ambient-planes')?.setData(collection(planeFeatures));
        ambientPlanesDirty = false;
        lastAmbientPlaneUpdate = now;
    }
}

function finishIntro() {
    if (!introActive) return;
    window.clearTimeout(introFallbackTimer);
    introFallbackTimer = 0;
    introActive = false;
    lastInteraction = performance.now();
    beginAmbientCycle();
}

function startIntro() {
    if (introStarted || latestState?.selected || !map.isStyleLoaded()) return;
    introStarted = true;
    introActive = true;
    clearAmbient();
    const duration = latestState?.reducedMotion ? 0 : 2200;
    if (duration === 0) {
        map.jumpTo({ center: [110, 20], zoom: homeZoom });
        finishIntro();
        return;
    }
    map.stop();
    map.jumpTo({ center: [110, 20], zoom: 0.68 });
    map.easeTo({
        center: [110, 20],
        zoom: homeZoom,
        duration,
        essential: true,
        easing: value => value < 0.5 ? 4 * value * value * value : 1 - Math.pow(-2 * value + 2, 3) / 2
    });
    introFallbackTimer = window.setTimeout(finishIntro, duration + 400);
}

function interruptIntro() {
    if (!introActive) return;
    map.stop();
    window.clearTimeout(introFallbackTimer);
    introFallbackTimer = 0;
    introActive = false;
    if (!latestState?.selected) beginAmbientCycle();
}

function scheduleIntro() {
    window.setTimeout(() => {
        if (introStarted || latestState?.selected) return;
        if (!map.isStyleLoaded()) {
            scheduleIntro();
            return;
        }
        startIntro();
    }, 0);
}

function applyViewportPadding() {
    const padding = latestState?.focusMode
        ? { top: 58, bottom: 220, left: 0, right: 0 }
        : { top: 58, bottom: 0, left: 372, right: 0 };
    map.setPadding(padding);
}

function resetCamera() {
    map.easeTo({
        center: [110, 20],
        zoom: homeZoom,
        duration: latestState?.reducedMotion ? 0 : 1400,
        pitch: 0,
        bearing: 0
    });
}

function updateProgress(progress) {
    targetProgress = clamp(progress);
    if (latestState) latestState.progress = targetProgress;
}

function updateState(state) {
    const previous = latestState;
    latestState = state;
    targetProgress = state.progress;
    if (!state.selected) scheduleIntro();
    if (!map.isStyleLoaded()) return;
    if (!previous || previous.focusMode !== state.focusMode || previous.sidebarExpanded !== state.sidebarExpanded) {
        applyViewportPadding();
    }
    const darkChanged = currentStyleDark !== state.theme.dark;
    currentStyleDark = state.theme.dark;
    if (darkChanged) {
        map.setStyle(`https://tiles.openfreemap.org/styles/${state.theme.dark ? 'dark' : 'liberty'}`);
        return;
    }
    applyTheme(state.theme);
    if (state.selected) {
        interruptIntro();
        clearAmbient();
        updateSelected(state);
        return;
    }
    if (!introStarted) {
        startIntro();
    } else if (previous?.selected) {
        resetCamera();
        map.once('moveend', beginAmbientCycle);
    }
    updateSelected(state);
    updateAmbient(performance.now());
}

window.takeAFlight = { updateState, updateProgress };

map.on('error', event => {
    if (!hasAnnouncedReady) post('error', event.error?.message || 'Vector map is unavailable');
});

map.on('load', () => {
    if (latestState) updateState(latestState);
});

function announceReady() {
    if (hasAnnouncedReady) return;
    hasAnnouncedReady = true;
    document.getElementById('loading').style.display = 'none';
    post('ready');
}

map.on('style.load', () => {
    selectedKey = '';
    appliedThemeKey = '';
    addSourcesAndLayers();
    loadWorldAirports();
    loadWorldRoutes();
    ambientLinesDirty = true;
    ambientPlanesDirty = true;
    if (latestState) {
        updateSelected(latestState);
        if (latestState.selected) {
            clearAmbient();
        } else if (introStarted && !introActive) {
            beginAmbientCycle();
        }
    }
    map.once('load', () => map.once('idle', announceReady));
});

function showAirportPopup(event) {
    const feature = event.features?.[0];
    if (!feature) return;
    const code = feature.properties.iata || feature.properties.ident;
    if (!code) return;
    airportPopup ??= new maplibregl.Popup({ closeButton: false, offset: 10, className: 'airport-popup' });
    airportPopup.setLngLat(feature.geometry.coordinates).setText(code).addTo(map);
    map.getCanvas().style.cursor = 'pointer';
}

function hideAirportPopup() {
    airportPopup?.remove();
    map.getCanvas().style.cursor = '';
}

map.on('mousemove', 'airport-route-point', showAirportPopup);
map.on('mouseleave', 'airport-route-point', hideAirportPopup);
map.on('mousemove', 'airport-local-point', showAirportPopup);
map.on('mouseleave', 'airport-local-point', hideAirportPopup);
map.on('movestart', hideAirportPopup);

map.on('dragstart', () => {
    lastInteraction = performance.now();
    interruptIntro();
});
map.on('moveend', () => {
    if (!latestState?.selected && !introActive) {
        rebuildAmbientRoutePool();
        updateAmbient(performance.now(), true);
    }
});
map.on('wheel', () => {
    lastInteraction = performance.now();
    interruptIntro();
});
map.on('touchstart', () => {
    lastInteraction = performance.now();
    interruptIntro();
});

setInterval(() => {
    if (!latestState || latestState.selected || latestState.reducedMotion || introActive || performance.now() - lastInteraction < 5000) return;
    const center = map.getCenter();
    map.easeTo({
        center: [((center.lng + 1.4 + 540) % 360) - 180, center.lat],
        duration: 10000,
        easing: value => value
    });
}, 11000);

function frame(now) {
    const delta = Math.min(0.1, (now - lastFrame) / 1000);
    lastFrame = now;
    if (latestState?.selected?.route?.length && now - lastPlaneUpdate > 33) {
        lastPlaneUpdate = now;
        displayedProgress += (targetProgress - displayedProgress) * (latestState.reducedMotion ? 1 : Math.min(1, delta * 9));
        updatePlane(displayedProgress);
    }
    if (!latestState?.reducedMotion && now - lastAmbientUpdate > 33) {
        lastAmbientUpdate = now;
        updateAmbient(now);
    }
    requestAnimationFrame(frame);
}

requestAnimationFrame(frame);
