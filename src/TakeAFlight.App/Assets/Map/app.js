import * as maplibregl from './maplibre-gl.mjs';
import { SolarLighting } from './solar-lighting.js';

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
const idleDriftDegrees = 1.4;
const idleDriftZoomFalloff = 1.25;
const followAircraftZoom = 10.4;
const followCameraDuration = 1200;
const maxAmbientRoutes = 100;
const ambientPoolSize = 100;
const ambientSpawnInterval = 90;
const ambientDrawDuration = 1100;
const ambientPlaneDelay = 280;
const ambientFlightDuration = 140000;
const ambientRouteSegments = 24;
const ambientPoolRefreshInterval = 45000;
const emptyAmbientPoolRetryInterval = 1000;
const ambientMinTakeoffInterval = 4500;
const ambientTakeoffJitter = 6500;
const ambientInitialTakeoffJitter = 5000;
const ambientRespawnDelay = 2200;
const ambientRespawnJitter = 3800;
const ambientCullInterval = 600;
const ambientMinZoomOut = 0.15;
const ambientFadeDuration = 650;
const ambientGridColumns = 4;
const ambientGridRows = 3;

let latestState = null;
let lastStateSequence = 0;
let selectedKey = '';
let previewKey = '';
let lastCameraKey = '';
let displayedProgress = 0;
let targetProgress = 0;
let lastFrame = performance.now();
let lastAmbientUpdate = 0;
let lastAmbientLineUpdate = 0;
let lastAmbientPlaneUpdate = 0;
let lastAmbientCull = 0;
let lastPlaneUpdate = 0;
let lastRenderedSelectedProgress = -1;
let lastSelectedFollowMode = null;
let followCameraReadyAt = 0;
let lastFollowCenter = null;
let lastInteraction = performance.now();
let currentStyleDark = false;
let hasAnnouncedReady = false;
let appliedThemeKey = '';
let introStarted = false;
let introActive = false;
let activeAmbient = [];
let ambientRoutePool = [];
let ambientCursor = 0;
let ambientDensityZoom;
let nextAmbientSpawnAt = 0;
let nextAmbientPoolRefreshAt = 0;
let ambientLinesDirty = true;
let ambientPlanesDirty = true;
let introFallbackTimer = 0;
let worldAirportFeatures = null;
let airportsWithRoutes = null;
let routeAdjacency = null;
let airportPopup = null;
let countryBoundaries = null;
let countryBoundaryRequest = null;
let locationLayerKey = '';
let locationCameraKey = '';
let selectedAirportMarkers = [];
let solarLighting;
let solarLabelHalos = new Map();
let enhancedSolarLabels = false;
const mapAttribution = document.getElementById('attribution');
const baseAttribution = mapAttribution.textContent;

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

window.addEventListener('keydown', event => {
    if (event.key === 'Escape' && !event.repeat)
        post('escape');
});

function updateSolarTint() {
    if (!map.getLayer('solar-lighting')) return;
    const visible = Boolean(latestState?.followLocalTime);
    const departure = latestState?.solarDepartureUtc;
    const time = departure == null ? Date.now() : departure + latestState.solarFlightMinutes * targetProgress * 60000;
    solarLighting.update(visible, time, latestState?.reducedMotion);
    if (enhancedSolarLabels === visible) return;
    enhancedSolarLabels = visible;
    for (const [id, width] of solarLabelHalos)
        map.setPaintProperty(id, 'text-halo-width', visible ? 1.4 : width);
}

function addSolarLighting(restored = false) {
    const layers = map.getStyle().layers;
    const firstLabel = layers.find(layer => layer.type === 'symbol' && layer.layout?.['text-field']);
    if (!restored) {
        solarLabelHalos = new Map(layers.filter(layer => layer.type === 'symbol' &&
            /^(label_(city|town|state|country)|airport$|place_(city|town|state|country))/.test(layer.id))
            .map(layer => [layer.id, layer.paint?.['text-halo-width']]));
    }
    enhancedSolarLabels = false;
    solarLighting = new SolarLighting(map, maplibregl.createTileMesh, firstLabel?.id, visible => {
        mapAttribution.textContent = visible ? baseAttribution + ' · NASA EOSDIS GIBS / VIIRS' : baseAttribution;
    });
    // Keep navigational boundaries and runway geometry legible over the night tint.
    for (const layer of layers) {
        if (layer.type === 'line' && (/^boundary(?:_|-)/.test(layer.id) || /^aeroway[-_]runway$/.test(layer.id)))
            map.moveLayer(layer.id, firstLabel?.id);
    }
}

function addSourcesAndLayers() {
    map.setProjection(projection);
    applyViewportPadding();
    addPlaneImage();
    addSolarLighting();
    addLocationLayers();
    map.addSource('ambient-routes', { type: 'geojson', data: collection([]) });
    map.addSource('ambient-planes', { type: 'geojson', data: collection([]) });
    map.addSource('preview-routes', { type: 'geojson', data: collection([]) });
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
        id: 'preview-route',
        type: 'line',
        source: 'preview-routes',
        layout: { 'line-cap': 'round', 'line-join': 'round', visibility: 'none' },
        paint: {
            'line-color': '#168c7c',
            'line-width': ['interpolate', ['linear'], ['zoom'], 1, 0.8, 6, 1.4],
            'line-opacity': 0.42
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
        paint: {
            'icon-color': '#168c7c',
            'icon-opacity': 0,
            'icon-opacity-transition': { duration: 900, delay: 0 }
        }
    });
    applyTheme(latestState?.theme);
}

function addLocationLayers() {
    map.addSource('location-areas', { type: 'geojson', data: collection([]) });
    map.addSource('location-centers', { type: 'geojson', data: collection([]) });
    const before = map.getStyle().layers.find(layer => layer.type === 'symbol')?.id;
    const color = locationColor(latestState?.theme);
    map.addLayer({
        id: 'location-area-fill',
        type: 'fill',
        source: 'location-areas',
        paint: { 'fill-color': color, 'fill-opacity': 0.32 }
    }, before);
    map.addLayer({
        id: 'location-area-outline',
        type: 'line',
        source: 'location-areas',
        paint: { 'line-color': color, 'line-width': 1.4, 'line-opacity': 0.82 }
    }, before);
    map.addLayer({
        id: 'location-center',
        type: 'circle',
        source: 'location-centers',
        paint: { 'circle-color': color, 'circle-radius': 4, 'circle-stroke-color': '#ffffff', 'circle-stroke-width': 1 }
    });
}

function locationColor(theme) {
    return ['case', ['==', ['get', 'side'], 'arrival'], theme?.gold ?? '#b97b25', theme?.accent ?? '#168c7c'];
}

async function loadWorldAirports() {
    try {
        if (!worldAirportFeatures) {
            const response = await fetch('./world-airports-map.json');
            if (!response.ok) throw new Error(`Airport data request failed: ${response.status}`);
            const data = await response.json();
            const airports = data.airports.map(airport => ({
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
            airportsWithRoutes = airports.filter(airport => airport.hasRoutes);
            worldAirportFeatures = collection(airports.map(airport => featurePoint([airport.longitude, airport.latitude], {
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
        if (latestState && !hasMapSelection(latestState) && !introActive)
            beginAmbientCycle();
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
    setPaint('preview-route', 'line-color', theme.accent);
    setPaint('selected-route', 'line-color', theme.accent);
    setPaint('traveled-route', 'line-color', theme.gold);
    setPaint('flight-plane', 'icon-color', theme.accent);
    const highlightColor = locationColor(theme);
    setPaint('location-area-fill', 'fill-color', highlightColor);
    setPaint('location-area-outline', 'line-color', highlightColor);
    setPaint('location-center', 'circle-color', highlightColor);
    for (const layer of map.getStyle().layers) {
        if (layer.type !== 'symbol' || layer.id.startsWith('flight-') || layer.id.startsWith('ambient-')) continue;
        try {
            map.setPaintProperty(layer.id, 'text-color', theme.text);
            map.setPaintProperty(layer.id, 'text-halo-color', theme.background);
        } catch {
        }
    }
}

function routeFitPadding(state) {
    if (state?.focusMode)
        return { top: 82, right: 76, bottom: 248, left: 76 };
    if (state?.mapImmersive)
        return { top: 78, right: 78, bottom: 78, left: 78 };
    return {
        top: 92,
        right: 76,
        bottom: 82,
        left: state?.sidebarExpanded ? 364 : 76
    };
}

function hasLocations(state) {
    return Boolean(state?.originLocation || state?.destinationLocation);
}

function hasRouteDisplay(state) {
    return Boolean(state?.selected || state?.preview?.routes?.length);
}

function hasMapSelection(state) {
    return hasLocations(state) || hasRouteDisplay(state);
}

function loadCountryBoundaries() {
    countryBoundaryRequest ??= fetch('./world-country-boundaries.json')
        .then(response => {
            if (!response.ok) throw new Error('Country boundaries unavailable');
            return response.json();
        })
        .then(data => new Map(data.features.map(feature => [feature.properties.code, feature])))
        .catch(() => new Map())
        .then(boundaries => {
            countryBoundaries = boundaries;
            if (latestState) updateLocations(latestState);
        });
}

// Choose the shortest span of longitude, including when points straddle the date line.
function locationBounds(points) {
    const longitudes = points.map(point => normalizedLongitude(point[0], 0)).sort((a, b) => a - b);
    let gap = 0;
    let west = longitudes[0];
    for (let i = 0; i < longitudes.length; i++) {
        const next = i + 1 < longitudes.length ? longitudes[i + 1] : longitudes[0] + 360;
        const distance = next - longitudes[i];
        if (distance > gap) {
            gap = distance;
            west = next;
        }
    }
    west = normalizedLongitude(west, 0);
    return [west, Math.min(...points.map(point => point[1])), west + 360 - gap, Math.max(...points.map(point => point[1]))];
}

function localHighlight(points, side) {
    const [west, south, east, north] = locationBounds(points);
    const center = [(west + east) / 2, (south + north) / 2];
    const radiusLat = Math.max(0.075, (north - south) * 0.64);
    const radiusLng = Math.max(radiusLat / Math.max(0.2, Math.cos(center[1] * Math.PI / 180)), (east - west) * 0.64);
    const ring = Array.from({ length: 32 }, (_, i) => {
        const angle = i * Math.PI / 16;
        return [center[0] + radiusLng * Math.cos(angle), clamp(center[1] + radiusLat * Math.sin(angle), -90, 90)];
    });
    ring.push(ring[0]);
    return {
        center,
        feature: { type: 'Feature', properties: { side }, geometry: { type: 'Polygon', coordinates: [ring] } },
        bounds: [center[0] - radiusLng, center[1] - radiusLat, center[0] + radiusLng, center[1] + radiusLat]
    };
}

function createAirportMarker(place, side) {
    const pin = document.createElement('div');
    pin.className = 'location-airport-pin';
    pin.dataset.side = side;
    pin.setAttribute('role', 'img');
    pin.setAttribute('aria-label', place.label);
    const badge = document.createElement('span');
    badge.textContent = place.code;
    pin.appendChild(badge);
    return new maplibregl.Marker({ element: pin }).setLngLat(place.points[0]).addTo(map);
}

function updateLocations(state) {
    const areasSource = map.getSource('location-areas');
    const centersSource = map.getSource('location-centers');
    if (!areasSource || !centersSource) return;
    const locations = state.focusMode ? [] : [
        [state.originLocation, 'departure'], [state.destinationLocation, 'arrival']
    ].filter(([place], index, all) => place && (index === 0 || place.key !== all[0][0]?.key));
    const usesCountries = locations.some(([place]) => place.kind === 'country');
    const waitingForBoundaries = usesCountries && countryBoundaries === null;
    if (waitingForBoundaries) loadCountryBoundaries();
    const key = JSON.stringify([locations.map(([place, side]) => [place.key, side]), usesCountries && countryBoundaries !== null]);
    const fit = locations.length > 0 && !waitingForBoundaries && !hasRouteDisplay(state);
    if (!fit) locationCameraKey = '';
    if (locationLayerKey === key && (!fit || locationCameraKey === key)) return;

    const areas = [];
    const centers = [];
    const fitPoints = [];
    const markers = [];
    for (const [place, side] of locations) {
        if (place.kind === 'country' && waitingForBoundaries) continue;
        const country = place.kind === 'country' ? countryBoundaries?.get(place.countryCode) : null;
        if (country) {
            const [west, south, east, north] = country.properties.bounds;
            areas.push({ ...country, properties: { side } });
            fitPoints.push([west, south], [(west + east) / 2, (south + north) / 2], [east, north]);
        } else if (place.points.length > 0 && place.kind === 'airport') {
            markers.push([place, side]);
            fitPoints.push(place.points[0]);
        } else if (place.points.length > 0) {
            const region = localHighlight(place.points, side);
            const [west, south, east, north] = region.bounds;
            areas.push(region.feature);
            centers.push(featurePoint(region.center, { side }));
            fitPoints.push([west, south], region.center, [east, north]);
        }
    }

    if (locationLayerKey !== key) {
        locationLayerKey = key;
        areasSource.setData(collection(areas));
        centersSource.setData(collection(centers));
        selectedAirportMarkers.forEach(marker => marker.remove());
        selectedAirportMarkers = markers.map(([place, side]) => createAirportMarker(place, side));
    }
    if (!fit || !fitPoints.length || locationCameraKey === key) return;
    locationCameraKey = key;
    const [west, south, east, north] = locationBounds(fitPoints);
    map.fitBounds([[west, clamp(south, -85, 85)], [east, clamp(north, -85, 85)]], {
        padding: routeFitPadding(state),
        maxZoom: locations.length === 1 && locations[0][0].kind === 'airport' ? 10 : 9,
        duration: state.reducedMotion ? 0 : 1050,
        pitch: 0,
        bearing: 0
    });
}

function fitSelectedRoute(route, state) {
    followCameraReadyAt = 0;
    lastFollowCenter = null;
    const bounds = route.reduce((result, point) => result.extend(point), new maplibregl.LngLatBounds(route[0], route[0]));
    map.fitBounds(bounds, {
        padding: routeFitPadding(state),
        maxZoom: 8.5,
        duration: state.reducedMotion ? 0 : 1500,
        pitch: 0,
        bearing: 0
    });
}

function fitPreviewRoutes(routes, state) {
    const points = routes.flat();
    if (!points.length) return;
    followCameraReadyAt = 0;
    lastFollowCenter = null;
    const bounds = points.reduce((result, point) => result.extend(point), new maplibregl.LngLatBounds(points[0], points[0]));
    map.fitBounds(bounds, {
        padding: routeFitPadding(state),
        maxZoom: routes.length === 1 ? 8.5 : 6.2,
        duration: state.reducedMotion ? 0 : 1500,
        pitch: 0,
        bearing: 0
    });
}

function followAircraft(route, progress, reducedMotion) {
    const duration = reducedMotion ? 0 : followCameraDuration;
    followCameraReadyAt = performance.now() + duration;
    lastFollowCenter = null;
    map.stop();
    map.easeTo({
        center: positionOnRoute(route, progress),
        zoom: followAircraftZoom,
        duration,
        pitch: 0,
        bearing: 0
    });
}

function updateSelected(state) {
    const selected = state.selected;
    const preview = state.preview;
    const hasSelected = Boolean(selected?.route?.length);
    const hasPreview = Boolean(preview?.routes?.length);
    const routeMode = hasSelected || hasPreview;
    const selectedVisibility = hasSelected ? 'visible' : 'none';
    const ambientVisibility = routeMode || hasLocations(state) ? 'none' : 'visible';
    map.setLayoutProperty('ambient-route', 'visibility', ambientVisibility);
    map.setLayoutProperty('ambient-plane', 'visibility', ambientVisibility);
    map.setLayoutProperty('airport-route-point', 'visibility', routeMode ? 'none' : 'visible');
    map.setLayoutProperty('airport-local-point', 'visibility', routeMode ? 'none' : 'visible');
    map.setLayoutProperty('preview-route', 'visibility', hasPreview ? 'visible' : 'none');
    ['selected-route', 'traveled-route', 'route-airport', 'flight-plane'].forEach(id => {
        map.setLayoutProperty(id, 'visibility', selectedVisibility);
    });
    map.setPaintProperty('flight-plane', 'icon-opacity', hasSelected ? 1 : 0);

    if (!hasPreview) {
        if (previewKey) {
            map.getSource('preview-routes')?.setData(collection([]));
            previewKey = '';
        }
    } else if (previewKey !== preview.key) {
        previewKey = preview.key;
        map.getSource('preview-routes')?.setData(collection(preview.routes.map(route => featureLine(route))));
    }

    if (!hasSelected) {
        if (selectedKey) {
            map.getSource('selected-route')?.setData(collection([]));
            map.getSource('traveled-route')?.setData(collection([]));
            map.getSource('route-airports')?.setData(collection([]));
            map.getSource('flight-plane')?.setData(collection([]));
        }
        selectedKey = '';
        displayedProgress = 0;
        targetProgress = 0;
        lastRenderedSelectedProgress = -1;
    } else {
        const route = selected.route;
        const routeChanged = selectedKey !== state.selectedKey;
        targetProgress = state.progress;
        if (routeChanged) {
            selectedKey = state.selectedKey;
            displayedProgress = targetProgress;
            lastRenderedSelectedProgress = -1;
            map.getSource('selected-route')?.setData(collection([featureLine(route)]));
            map.getSource('route-airports')?.setData(collection([
                featurePoint(route[0], { color: state.theme.accent }),
                featurePoint(route[route.length - 1], { color: state.theme.gold })
            ]));
        }
        updatePlane(displayedProgress, route);
    }

    const cameraKey = hasSelected ? state.selectedKey : hasPreview ? preview.key : '';
    const modeChanged = lastSelectedFollowMode !== state.followAircraft;
    if (cameraKey !== lastCameraKey || modeChanged) {
        lastCameraKey = cameraKey;
        lastSelectedFollowMode = state.followAircraft;
        if (hasSelected) {
            if (state.followAircraft)
                followAircraft(selected.route, displayedProgress, state.reducedMotion);
            else
                fitSelectedRoute(selected.route, state);
        } else if (hasPreview) {
            fitPreviewRoutes(preview.routes, state);
        }
    }
}

function updateFollowCamera(now) {
    if (!latestState?.selected?.route?.length || !latestState.focusMode || !latestState.followAircraft || now < followCameraReadyAt || map.isMoving())
        return;
    const center = positionOnRoute(latestState.selected.route, displayedProgress);
    if (lastFollowCenter &&
        Math.abs(center[0] - lastFollowCenter[0]) < 0.00001 &&
        Math.abs(center[1] - lastFollowCenter[1]) < 0.00001)
        return;
    lastFollowCenter = center;
    map.jumpTo({ center });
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
    ambientDensityZoom = undefined;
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

function ambientCellLookup(bounds) {
    const west = bounds.getWest();
    const east = bounds.getEast();
    const south = bounds.getSouth();
    const north = bounds.getNorth();
    const width = east >= west ? east - west : 360 - west + east;
    const columnScale = ambientGridColumns / Math.max(width, .0001);
    const rowScale = ambientGridRows / Math.max(north - south, .0001);
    return (longitude, latitude) => {
        if (latitude < south || latitude > north) return -1;
        const x = normalizedLongitude(longitude, west);
        if (x > width) return -1;
        const column = Math.min(ambientGridColumns - 1, Math.floor(x * columnScale));
        const row = Math.min(ambientGridRows - 1, Math.floor((latitude - south) * rowScale));
        return row * ambientGridColumns + column;
    };
}

function sampleVisibleAirports(cellAt) {
    const cells = Array.from({ length: ambientGridColumns * ambientGridRows }, () => []);
    for (const airport of airportsWithRoutes) {
        const cell = cellAt(airport.longitude, airport.latitude);
        if (cell >= 0) cells[cell].push(airport);
    }
    const selected = [];
    const offset = Math.floor(Math.random() * cells.length);
    while (selected.length < ambientPoolSize) {
        const before = selected.length;
        for (let i = 0; i < cells.length && selected.length < ambientPoolSize; i++) {
            const cell = (i + offset) % cells.length;
            const airports = cells[cell];
            if (!airports.length) continue;
            const index = Math.floor(Math.random() * airports.length);
            selected.push({ airport: airports[index], cell });
            airports[index] = airports[airports.length - 1];
            airports.pop();
        }
        if (selected.length === before) break;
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
    if (!airportsWithRoutes || !routeAdjacency) {
        ambientRoutePool = [];
        nextAmbientPoolRefreshAt = now + 1000;
        return;
    }
    const cellAt = ambientCellLookup(map.getBounds());
    const keys = new Set();
    for (const item of activeAmbient) {
        item.cell = cellAt(...item.route[0]);
        if (item.retireAt != null) keys.add(item.key);
    }
    const airports = sampleVisibleAirports(cellAt);
    const pool = [];
    for (const { airport, cell } of airports) {
        const route = chooseWeightedRoute(airport.ident, keys);
        if (!route) continue;
        keys.add(route.key);
        pool.push({
            key: route.key,
            route: orientedRouteGeometry(route, airport.ident),
            distanceKm: route.distanceKm,
            cell
        });
    }
    ambientRoutePool = pool;
    ambientCursor = 0;
    nextAmbientPoolRefreshAt = now + (pool.length ? ambientPoolRefreshInterval : emptyAmbientPoolRetryInterval);
}

function spawnAmbientRoute(now) {
    if (!ambientRoutePool.length || activeAmbient.length >= maxAmbientRoutes) return false;
    const activeKeys = new Set(activeAmbient.map(item => item.key));
    const cellCounts = new Uint16Array(ambientGridColumns * ambientGridRows);
    for (const item of activeAmbient) {
        if (item.retireAt == null && item.cell >= 0) cellCounts[item.cell]++;
    }
    const bounds = map.getBounds();
    const reducedMotion = latestState.reducedMotion;
    let candidate;
    let lowestCount = Infinity;
    for (let attempt = 0; attempt < ambientRoutePool.length; attempt++) {
        const index = (ambientCursor + attempt) % ambientRoutePool.length;
        const item = ambientRoutePool[index];
        const count = cellCounts[item.cell];
        if (count >= lowestCount || activeKeys.has(ambientRouteKey(item)) || !routeInViewport(item.route, bounds)) continue;
        lowestCount = count;
        candidate = { item, index };
        if (count === 0) break;
    }
    if (!candidate) return false;
    const { item, index } = candidate;
    ambientCursor = (index + 1) % ambientRoutePool.length;
    const planeCount = chooseAmbientPlaneCount(item.distanceKm || routeDistanceKm(item.route));
    const planeAt = now + (reducedMotion ? 0 : ambientDrawDuration + ambientPlaneDelay);
    activeAmbient.push({
        key: ambientRouteKey(item),
        route: item.route,
        cell: item.cell,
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

function rebalanceAmbientZoom(now) {
    const zoom = map.getZoom();
    if (ambientDensityZoom == null || zoom > ambientDensityZoom) ambientDensityZoom = zoom;
    const zoomOut = ambientDensityZoom - zoom;
    if (zoomOut < ambientMinZoomOut) return;
    ambientDensityZoom = zoom;

    // Each zoom level doubles the linear scale, so projected area changes by a factor of four.
    const bounds = map.getBounds();
    const eligible = activeAmbient.filter(item => item.retireAt == null && routeInViewport(item.route, bounds));
    const expectedCount = eligible.length * (1 - 4 ** -zoomOut);
    const retireCount = Math.min(eligible.length - 1, Math.floor(expectedCount + Math.random()));
    if (retireCount <= 0) return;
    for (let i = 0; i < retireCount; i++) {
        const index = i + Math.floor(Math.random() * (eligible.length - i));
        const item = eligible[index];
        eligible[index] = eligible[i];
        item.retireAt = now;
        item.retireDuration = latestState.reducedMotion ? 0 : ambientFadeDuration * (.8 + .4 * Math.random());
    }
    ambientLinesDirty = true;
    ambientPlanesDirty = true;
}

function ambientVisibility(item, now) {
    if (item.retireAt == null) return 1;
    const progress = item.retireDuration > 0 ? clamp((now - item.retireAt) / item.retireDuration) : 1;
    return 1 - progress * progress * (3 - 2 * progress);
}

function beginAmbientCycle() {
    if (!latestState || hasMapSelection(latestState) || introActive) return;
    if (!map.getSource('ambient-routes')) return;
    ambientDensityZoom ??= map.getZoom();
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
    if (!latestState || hasMapSelection(latestState) || introActive) return;
    if (!map.getSource('ambient-routes') || !routeAdjacency || !airportsWithRoutes) return;
    const previousCount = activeAmbient.length;
    const stillVisible = item => item.retireAt == null || now < item.retireAt + item.retireDuration;
    if (force || now - lastAmbientCull >= ambientCullInterval) {
        const bounds = map.getBounds();
        activeAmbient = activeAmbient.filter(item => stillVisible(item) && routeInViewport(item.route, bounds));
        lastAmbientCull = now;
    } else if (activeAmbient.some(item => !stillVisible(item))) {
        activeAmbient = activeAmbient.filter(stillVisible);
    }
    if (activeAmbient.length !== previousCount) {
        ambientLinesDirty = true;
        ambientPlanesDirty = true;
    }
    if (now >= nextAmbientPoolRefreshAt)
        rebuildAmbientRoutePool();
    while (activeAmbient.length < maxAmbientRoutes && now >= nextAmbientSpawnAt) {
        if (!spawnAmbientRoute(now)) {
            nextAmbientSpawnAt = now + 500;
            break;
        }
        nextAmbientSpawnAt = now + (latestState.reducedMotion ? 0 : ambientSpawnInterval);
    }
    const linesAnimating = activeAmbient.some(item =>
        item.retireAt != null || (item.duration > 0 && now < item.startAt + item.duration + 120));
    if (ambientLinesDirty || (linesAnimating && (force || now - lastAmbientLineUpdate > 33))) {
        const lineFeatures = [];
        for (const item of activeAmbient) {
            const elapsed = now - item.startAt;
            const progress = item.duration === 0 ? 1 : clamp(elapsed / item.duration);
            if (progress <= 0) continue;
            const eased = 1 - Math.pow(1 - progress, 3);
            const opacity = 0.34 * (item.duration === 0 ? 1 : clamp(elapsed / 350)) * ambientVisibility(item, now);
            lineFeatures.push(featureLine(progress === 1 ? item.route : partialRoute(item.route, eased), { opacity }));
        }
        map.getSource('ambient-routes')?.setData(collection(lineFeatures));
        ambientLinesDirty = false;
        lastAmbientLineUpdate = now;
    }
    let planesChanged = false;
    for (const item of activeAmbient) {
        if (item.retireAt == null) planesChanged = updateAmbientTakeoffs(item, now) || planesChanged;
    }
    if (planesChanged)
        ambientPlanesDirty = true;

    const hasPlanes = activeAmbient.some(item => item.planes.some(plane => now >= plane.startAt));
    if (ambientPlanesDirty || (hasPlanes && (force || now - lastAmbientPlaneUpdate > 33))) {
        const planeFeatures = [];
        for (const item of activeAmbient) {
            const visibility = ambientVisibility(item, now);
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
                const opacity = 0.92 * clamp(progress / 0.035) * clamp((1.02 - rawProgress) / 0.08) * visibility;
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
    if (!hasMapSelection(latestState) && map.getZoom() < homeZoom - 0.6) {
        map.jumpTo({ center: [110, 20], zoom: homeZoom });
    }
    lastInteraction = performance.now();
    beginAmbientCycle();
}

function startIntro() {
    if (introStarted || hasMapSelection(latestState) || !map.isStyleLoaded()) return;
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
        if (introStarted || hasMapSelection(latestState)) return;
        if (!map.isStyleLoaded()) {
            scheduleIntro();
            return;
        }
        startIntro();
    }, 0);
}

const glassOverlay = document.getElementById('glass-overlays');
const glassNodes = new Map();

function updateGlassIslands(islands) {
    if (!glassOverlay) return;
    const active = new Set();
    for (const island of islands) {
        if (!island?.key) continue;
        active.add(island.key);
        let node = glassNodes.get(island.key);
        if (!node) {
            node = document.createElement('div');
            node.className = 'glass-island';
            glassOverlay.appendChild(node);
            glassNodes.set(island.key, node);
        }
        node.style.left = `${island.x}px`;
        node.style.top = `${island.y}px`;
        node.style.width = `${island.width}px`;
        node.style.height = `${island.height}px`;
        node.classList.toggle('glass-panel', Boolean(island.path));
        node.style.clipPath = island.path ? `path("${island.path}")` : '';
        node.style.borderRadius = island.path ? '' : `${island.radius}px`;
        if (!node.classList.contains('visible'))
            requestAnimationFrame(() => node.classList.add('visible'));
    }
    for (const [key, node] of glassNodes) {
        if (!active.has(key))
            node.classList.remove('visible');
    }
}

function applyViewportPadding() {
    const padding = latestState?.mapImmersive
        ? { top: 0, bottom: 0, left: 0, right: 0 }
        : latestState?.focusMode
            ? { top: 58, bottom: 220, left: 0, right: 0 }
            : { top: 58, bottom: 0, left: latestState?.sidebarExpanded ? 296 : 0, right: 0 };
    map.setPadding(padding);
}

const sidebarGlassPanel = document.getElementById('sidebar-glass');
const sidebarToolbarGlass = document.getElementById('sidebar-toolbar-glass');
let sidebarGlassGeometry;
let sidebarGlassFrame = 0;

function paintSidebarGlass() {
    sidebarGlassFrame = 0;
    const { sidebar, sidebarTransition, sidebarToolbar } = sidebarGlassGeometry;
    const elapsed = sidebarTransition ? Date.now() - sidebarTransition.startedAt : 0;
    const t = sidebarTransition?.duration > 0 ? clamp(elapsed / sidebarTransition.duration) : 1;
    const eased = t < 0.5 ? 4 * t * t * t : 1 - Math.pow(-2 * t + 2, 3) / 2;
    const progress = sidebarTransition ? sidebarTransition.from + (sidebarTransition.to - sidebarTransition.from) * eased : 1;

    sidebarGlassPanel.style.opacity = sidebar ? progress : 0;
    if (sidebar)
        sidebarGlassPanel.style.transform = `translate3d(${-(sidebarTransition?.travel ?? 320) * (1 - progress)}px,0,0)`;
    sidebarToolbarGlass.style.opacity = sidebarToolbar ? 1 - progress : 0;
    if (sidebarToolbar) {
        const x = sidebarToolbar.collapsedLeft + (sidebarToolbar.expandedLeft - sidebarToolbar.collapsedLeft) * progress;
        sidebarToolbarGlass.style.transform = `translate3d(${x}px,${sidebarToolbar.top}px,0)`;
    }
    if (t < 1 && (sidebar || sidebarToolbar))
        sidebarGlassFrame = requestAnimationFrame(paintSidebarGlass);
}

function updateGlassGeometry(geometry) {
    updateGlassIslands(geometry.islands);
    sidebarGlassGeometry = geometry;
    const { sidebar, sidebarToolbar } = geometry;
    if (sidebar) {
        sidebarGlassPanel.style.left = `${sidebar.x}px`;
        sidebarGlassPanel.style.top = `${sidebar.y}px`;
        sidebarGlassPanel.style.width = `${sidebar.w}px`;
        sidebarGlassPanel.style.height = `${sidebar.h}px`;
        sidebarGlassPanel.style.clipPath = `path("${sidebar.path}")`;
    }
    if (sidebarToolbar) {
        sidebarToolbarGlass.style.width = `${sidebarToolbar.width}px`;
        sidebarToolbarGlass.style.height = `${sidebarToolbar.height}px`;
    }
    if (sidebarGlassFrame)
        cancelAnimationFrame(sidebarGlassFrame);
    paintSidebarGlass();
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
    if (latestState) {
        latestState.progress = targetProgress;
        if (latestState.solarDepartureUtc != null && latestState.followLocalTime)
            updateSolarTint();
    }
}

function updateState(state) {
    if (typeof state.sequence === 'number' && state.sequence < lastStateSequence) return;
    if (typeof state.sequence === 'number') lastStateSequence = state.sequence;
    const previous = latestState;
    latestState = state;
    targetProgress = state.progress;
    const hasSelection = hasMapSelection(state);
    if (!hasSelection) scheduleIntro();
    if (!previous || previous.focusMode !== state.focusMode || previous.sidebarExpanded !== state.sidebarExpanded || previous.mapImmersive !== state.mapImmersive) {
        applyViewportPadding();
    }
    if (!map.getSource('location-areas')) return;
    const darkChanged = currentStyleDark !== state.theme.dark;
    currentStyleDark = state.theme.dark;
    if (darkChanged) {
        map.setStyle(`https://tiles.openfreemap.org/styles/${state.theme.dark ? 'dark' : 'liberty'}`, { diff: false });
        return;
    }
    applyTheme(state.theme);
    if (previous?.followLocalTime !== state.followLocalTime) {
        lastClockBackdropLuma = -1;
        map.triggerRepaint();
    }
    updateSolarTint();
    if (hasSelection) {
        interruptIntro();
        if (!hasMapSelection(previous))
            clearAmbient();
        updateSelected(state);
        updateLocations(state);
        return;
    }
    updateLocations(state);
    if (!introStarted) {
        startIntro();
    } else if (hasMapSelection(previous)) {
        resetCamera();
        map.once('moveend', beginAmbientCycle);
    }
    updateSelected(state);
    updateAmbient(performance.now());
}

window.takeAFlight = { updateState, updateProgress, updateGlassGeometry };

const clockBackdropSamples = new Uint8Array(24 * 16 * 4);
const clockBackdropHistogram = new Uint16Array(256);
let lastClockBackdropSample = -Infinity;
let lastClockBackdropLuma = -1;

function reportClockBackdrop(now) {
    if (!latestState?.followLocalTime || latestState.mapImmersive || now - lastClockBackdropSample < 500)
        return;
    const canvas = map.getCanvas();
    const gl = canvas.getContext('webgl2');
    if (!gl || gl.isContextLost() || canvas.clientWidth <= 0 || canvas.clientHeight <= 0) return;
    const width = gl.drawingBufferWidth;
    const height = gl.drawingBufferHeight;
    if (width < 24 || height < 16) return;
    lastClockBackdropSample = now;
    const center = (canvas.clientWidth + (latestState.sidebarExpanded ? 296 : 0)) / 2;
    const x = Math.max(0, Math.min(width - 24, Math.round(center * width / canvas.clientWidth) - 12));
    const y = Math.max(0, Math.min(height - 16, height - Math.round(37 * height / canvas.clientHeight) - 8));
    gl.readPixels(x, y, 24, 16, gl.RGBA, gl.UNSIGNED_BYTE, clockBackdropSamples);
    clockBackdropHistogram.fill(0);
    let valid = 0;
    for (let i = 0; i < clockBackdropSamples.length; i += 4) {
        if (clockBackdropSamples[i + 3] < 250) continue;
        const luma = Math.round(0.2126 * clockBackdropSamples[i] +
            0.7152 * clockBackdropSamples[i + 1] + 0.0722 * clockBackdropSamples[i + 2]);
        clockBackdropHistogram[luma]++;
        valid++;
    }
    if (valid === 0) return;
    const midpoint = valid / 2;
    for (let luma = 0, total = 0; luma < clockBackdropHistogram.length; luma++) {
        total += clockBackdropHistogram[luma];
        if (total < midpoint) continue;
        if (lastClockBackdropLuma !== luma) {
            lastClockBackdropLuma = luma;
            post('clock-backdrop', String(luma));
        }
        break;
    }
}

let frameCount = 0;
let frameWindowStart = performance.now();
map.on('render', () => {
    frameCount++;
    reportClockBackdrop(performance.now());
});
setInterval(() => {
    const now = performance.now();
    const elapsed = now - frameWindowStart;
    if (hasAnnouncedReady && elapsed > 0) {
        post('frame', (frameCount * 1000 / elapsed).toFixed(2));
    }
    frameCount = 0;
    frameWindowStart = now;
}, 500);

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
    previewKey = '';
    lastCameraKey = '';
    locationLayerKey = '';
    appliedThemeKey = '';
    // A WebGL restoration reloads serialized layers, which omit custom WebGL layers.
    if (map.getSource('location-areas')) {
        map.setProjection(projection);
        addSolarLighting(true);
    } else {
        addSourcesAndLayers();
    }
    updateSolarTint();
    loadWorldAirports();
    loadWorldRoutes();
    ambientLinesDirty = true;
    ambientPlanesDirty = true;
    if (latestState) {
        applyViewportPadding();
        updateSelected(latestState);
        updateLocations(latestState);
        if (hasMapSelection(latestState)) {
            clearAmbient();
        } else if (!introStarted) {
            scheduleIntro();
        } else if (!introActive) {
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
    if ([latestState?.originLocation, latestState?.destinationLocation].some(place =>
        place?.kind === 'airport' && place.code === code)) return;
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
    if (!hasMapSelection(latestState) && !introActive) {
        const now = performance.now();
        if (latestState) rebalanceAmbientZoom(now);
        rebuildAmbientRoutePool();
        updateAmbient(now, true);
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

setInterval(updateSolarTint, 1000);

setInterval(() => {
    if (!latestState || hasMapSelection(latestState) || latestState.reducedMotion || introActive || performance.now() - lastInteraction < 5000) return;
    const center = map.getCenter();
    // World scale doubles per zoom level. Reduce the longitude step a little
    // faster so the drift also slows down on screen as the user zooms in.
    const zoomAboveHome = Math.max(0, map.getZoom() - homeZoom);
    const drift = idleDriftDegrees * 2 ** (-idleDriftZoomFalloff * zoomAboveHome);
    map.easeTo({
        center: [((center.lng + drift + 540) % 360) - 180, center.lat],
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
        updateFollowCamera(now);
    }
    if (!latestState?.reducedMotion && !hasMapSelection(latestState) && now - lastAmbientUpdate > 33) {
        lastAmbientUpdate = now;
        updateAmbient(now);
    }
    requestAnimationFrame(frame);
}

requestAnimationFrame(frame);
