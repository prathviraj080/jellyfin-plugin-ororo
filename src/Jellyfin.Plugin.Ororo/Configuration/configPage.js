// Settings page for the Ororo.tv (unofficial) plugin. Plain JS, no build step, no outside network calls:
// everything goes through Jellyfin's own API (ApiClient) to /Ororo/Admin/*.
const api = (path, method, body) => {
    const options = { type: method || 'GET', url: ApiClient.getUrl('Ororo/Admin/' + path), dataType: 'json' };
    if (body !== undefined) {
        options.data = JSON.stringify(body);
        options.contentType = 'application/json';
    }
    return ApiClient.ajax(options);
};

const esc = (s) => String(s == null ? '' : s).replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const list = (s) => String(s || '').split(',').map((x) => x.trim()).filter((x) => x.length > 0);
const num = (v) => (v === '' || v == null || isNaN(Number(v)) ? null : Number(v));
const errorText = (e) => (e && e.status ? 'HTTP ' + e.status : (e && e.message) || 'request failed');
// ApiClient.ajax rejects with the fetch Response; read our {message} from its body when there is one.
const failMessage = (e) => Promise.resolve(e && typeof e.json === 'function' ? e.json().catch(() => null) : null)
    .then((b) => (b && b.message) || errorText(e));

const filterTemplate = (kind) => `
    <div class="ororo-row">
        <div class="inputContainer"><input is="emby-input" type="text" data-f="IncludeGenres" list="OroroGenreList" label="Only genres (comma-separated)" /></div>
        <div class="inputContainer"><input is="emby-input" type="text" data-f="ExcludeGenres" list="OroroGenreList" label="Never genres" /></div>
        <div class="inputContainer"><input is="emby-input" type="text" data-f="Countries" list="OroroCountryList" label="Countries (codes, e.g. US, GB)" /></div>
    </div>
    <div class="ororo-row">
        <div class="inputContainer"><input is="emby-input" type="number" data-f="YearFrom" label="Year from" /></div>
        <div class="inputContainer"><input is="emby-input" type="number" data-f="YearTo" label="Year to" /></div>
        <div class="inputContainer"><input is="emby-input" type="number" step="0.1" min="0" max="10" data-f="MinImdbRating" label="Min IMDb rating" /></div>
    </div>
    <div class="ororo-row">
        <div class="selectContainer"><select is="emby-select" data-f="Resolution" label="Resolution">
            <option value="Any">Any</option><option value="HD">HD</option><option value="SD">SD</option></select></div>
        <div class="inputContainer"><input is="emby-input" type="number" min="0" data-f="MinLength" label="Min length (min)" /></div>
        <div class="inputContainer"><input is="emby-input" type="number" min="0" data-f="MaxLength" label="Max length (min)" /></div>
    </div>
    <div class="ororo-row">
        ${kind === 'Shows' ? `<div class="selectContainer"><select is="emby-select" data-f="ShowStatus" label="Status">
            <option value="Any">Any</option><option value="Running">Still running</option><option value="Ended">Ended</option></select></div>` : ''}
        <div class="inputContainer"><input is="emby-input" type="date" data-f="AddedSinceUtc" label="Added or updated since" /></div>
    </div>`;

export default function (view) {
    let config = null;
    let lastStatus = null;
    const $ = (sel) => view.querySelector(sel);
    const kindEl = (kind) => view.querySelector('.ororo-kind[data-kind="' + kind + '"]');

    view.querySelectorAll('.ororo-kind').forEach((el) => {
        el.querySelector('.ororo-filters').innerHTML = filterTemplate(el.getAttribute('data-kind'));
    });
    if (!view.querySelector('#OroroGenreList')) {
        view.insertAdjacentHTML('beforeend', '<datalist id="OroroGenreList"></datalist><datalist id="OroroCountryList"></datalist>');
    }

    const readSelection = (kind) => {
        const el = kindEl(kind);
        const f = {};
        el.querySelectorAll('[data-f]').forEach((input) => {
            const key = input.getAttribute('data-f');
            const v = input.value;
            if (key === 'IncludeGenres' || key === 'ExcludeGenres') f[key] = list(v);
            else if (key === 'Countries') f[key] = list(v).map((c) => c.toUpperCase());
            else if (key === 'Resolution' || key === 'ShowStatus') f[key] = v || 'Any';
            else if (key === 'AddedSinceUtc') f[key] = v ? v + 'T00:00:00Z' : null;
            else f[key] = num(v);
        });
        if (!f.ShowStatus) f.ShowStatus = 'Any';
        return {
            Sort: el.querySelector('.ororo-sort').value,
            SortDescending: el.querySelector('.ororo-desc').value === 'true',
            Limit: num(el.querySelector('.ororo-limit').value),
            Filters: f
        };
    };

    const writeSelection = (kind, sel) => {
        const el = kindEl(kind);
        sel = sel || {};
        const f = sel.filters || {};
        el.querySelector('.ororo-sort').value = sel.sort || 'Newest';
        el.querySelector('.ororo-desc').value = sel.sortDescending === false ? 'false' : 'true';
        el.querySelector('.ororo-limit').value = sel.limit == null ? '' : sel.limit;
        el.querySelectorAll('[data-f]').forEach((input) => {
            const key = input.getAttribute('data-f');
            const camel = key.charAt(0).toLowerCase() + key.slice(1);
            const v = f[camel];
            if (Array.isArray(v)) input.value = v.join(', ');
            else if (key === 'AddedSinceUtc') input.value = v ? String(v).substring(0, 10) : '';
            else input.value = v == null ? (input.tagName === 'SELECT' ? 'Any' : '') : v;
        });
    };

    const renderOverrides = () => {
        const chips = (arr, which) => (arr || []).map((t, i) =>
            `<span class="ororo-chip">${esc(t.kind)}: ${esc(t.name || t.id)}<button type="button" data-remove="${which}" data-i="${i}" title="Remove">×</button></span>`).join('') || '<em>none</em>';
        $('#OroroInclude').innerHTML = chips(config.alwaysInclude, 'alwaysInclude');
        $('#OroroExclude').innerHTML = chips(config.alwaysExclude, 'alwaysExclude');
    };

    const fill = (c) => {
        config = c;
        $('#OroroUsername').value = c.username || '';
        $('#OroroPassword').value = c.password || '';
        $('#OroroEnableMovies').checked = !!c.enableMovies;
        $('#OroroEnableShows').checked = !!c.enableShows;
        writeSelection('Movies', c.movies);
        writeSelection('Shows', c.shows);
        $('#OroroMaxPerRun').value = c.maxTitlesPerRun;
        $('#OroroKeepFavorites').checked = !!c.keepJellyfinFavorites;
        $('#OroroSkipOwned').checked = c.skipOwnedTitles !== false;
        $('#OroroMark').checked = c.markOroroTitles !== false;
        $('#OroroBadge').value = c.posterBadgeText || '';
        $('#OroroQuality').value = c.quality || 'Best';
        $('#OroroDelivery').value = c.delivery || 'Auto';
        $('#OroroBaseUrlMode').value = c.baseUrlMode || 'Auto';
        $('#OroroCustomBaseUrl').value = c.customBaseUrl || '';
        $('#OroroArtwork').checked = c.writeOroroArtwork !== false;
        $('#OroroRootPath').value = c.rootPath || '';
        $('#OroroThreshold').value = c.deleteThresholdPercent;
        $('#OroroGrace').value = c.removalGraceDays;
        $('#OroroCustomUrlContainer').style.display = c.baseUrlMode === 'Custom' ? '' : 'none';
        renderOverrides();
    };

    const collect = () => Object.assign({}, config, {
        username: $('#OroroUsername').value.trim(),
        password: $('#OroroPassword').value,
        enableMovies: $('#OroroEnableMovies').checked,
        enableShows: $('#OroroEnableShows').checked,
        movies: readSelection('Movies'),
        shows: readSelection('Shows'),
        maxTitlesPerRun: num($('#OroroMaxPerRun').value) || 0,
        keepJellyfinFavorites: $('#OroroKeepFavorites').checked,
        skipOwnedTitles: $('#OroroSkipOwned').checked,
        markOroroTitles: $('#OroroMark').checked,
        posterBadgeText: $('#OroroBadge').value.trim(),
        quality: $('#OroroQuality').value,
        delivery: $('#OroroDelivery').value,
        baseUrlMode: $('#OroroBaseUrlMode').value,
        customBaseUrl: $('#OroroCustomBaseUrl').value.trim(),
        writeOroroArtwork: $('#OroroArtwork').checked,
        rootPath: $('#OroroRootPath').value.trim(),
        deleteThresholdPercent: num($('#OroroThreshold').value) == null ? 10 : num($('#OroroThreshold').value),
        removalGraceDays: num($('#OroroGrace').value) == null ? 7 : num($('#OroroGrace').value)
    });

    const loadStatus = () => api('Status').then((s) => {
        lastStatus = s;
        const last = s.history && s.history[0];
        $('#OroroVersion').textContent = s.version || '';
        $('#OroroAutoUrl').textContent = 'Play links use: ' + s.baseUrl + (s.baseUrl !== s.autoBaseUrl ? ' (Auto would use ' + s.autoBaseUrl + ')' : '');
        $('#OroroStatus').innerHTML =
            (s.running ? '<strong>Sync running…</strong><br>' : '') +
            (s.scanning ? '<strong>Jellyfin is scanning the Ororo libraries</strong> (new titles appear as it goes; on a small server the first batch can take a while).<br>' : '') +
            'Last result: ' + esc(s.lastStatus || 'never run') + '<br>' +
            'Synced: ' + s.movies + ' movies, ' + s.shows + ' shows, ' + s.episodes + ' episodes' +
            (s.badgeBytes ? '<br>Poster badges use ' + (s.badgeBytes / 1048576).toFixed(0) + ' MB' : '') +
            (s.lastSuccessUtc ? '<br>Last sync finished: ' + esc(new Date(s.lastSuccessUtc).toLocaleString()) : '') +
            (last && last.pending ? '<br>' + last.pending + ' new titles wait for the next runs.' : '');
        $('#OroroGuard').textContent = s.lastGuardBlock ? 'Removals blocked by the safety guard: ' + s.lastGuardBlock : '';
        $('#OroroAccept').style.display = s.lastGuardBlock && s.lastGuardBlock.indexOf('shrank') >= 0 ? '' : 'none';
        const libs = s.libraries || [];
        $('#OroroLibraries').innerHTML = 'Folder: <code>' + esc(s.root) + '</code>' + (s.rootManaged ? '' : ' (not created yet)') + '<br>' +
            (libs.length ? 'Libraries: ' + libs.map((l) => esc(l.name) + ' (' + esc(l.collectionType) + ')').join(', ')
                : '<span class="ororo-warn">No Ororo libraries yet: press Create libraries.</span>');
        $('#OroroHistory').innerHTML = (s.history || []).length === 0 ? '' :
            '<tr><th>Started</th><th>+</th><th>~</th><th>−</th><th>Errors</th><th>Files</th><th>Secs</th><th>Result</th></tr>' +
            s.history.map((h) => `<tr><td>${esc(new Date(h.startedUtc).toLocaleString())}</td><td>${h.added}</td><td>${h.updated}</td><td>${h.removed}</td><td>${h.errors}</td><td>${h.filesWritten}</td><td>${h.durationSec}</td><td>${esc(h.status)}</td></tr>`).join('');
    }).catch((e) => { $('#OroroStatus').textContent = 'Could not load status: ' + errorText(e); });

    const loadFacets = () => api('Genres').then((g) => {
        $('#OroroGenreList') && ($('#OroroGenreList').innerHTML = (g.genres || []).map((x) => '<option value="' + esc(x) + '">').join(''));
        $('#OroroCountryList') && ($('#OroroCountryList').innerHTML = (g.countries || []).map((x) => '<option value="' + esc(x) + '">').join(''));
    }).catch(() => { /* optional */ });

    const load = () => {
        Dashboard.showLoadingMsg();
        return api('Config').then(fill).then(loadStatus).then(loadFacets)
            .catch((e) => Dashboard.alert('Could not load the Ororo settings: ' + errorText(e)))
            .finally(() => Dashboard.hideLoadingMsg());
    };

    const save = () => {
        Dashboard.showLoadingMsg();
        return api('Config', 'POST', collect()).then((c) => { fill(c); Dashboard.processPluginConfigurationUpdateResult(); return loadStatus(); })
            .catch((e) => failMessage(e).then((msg) => {
                Dashboard.hideLoadingMsg();
                Dashboard.alert('Not saved: ' + msg);
                throw e;
            }));
    };

    $('#OroroConfigForm').addEventListener('submit', (ev) => { ev.preventDefault(); save().catch(() => {}); return false; });

    $('#OroroTestLogin').addEventListener('click', () => {
        const out = $('#OroroLoginResult');
        out.className = '';
        out.textContent = 'Testing…';
        api('TestLogin', 'POST', { username: $('#OroroUsername').value.trim(), password: $('#OroroPassword').value })
            .then((r) => { out.className = r.ok ? 'ororo-ok' : 'ororo-error'; out.textContent = r.message; })
            .catch((e) => { out.className = 'ororo-error'; out.textContent = errorText(e); });
    });

    $('#OroroPreset').addEventListener('change', (ev) => {
        const name = ev.target.value;
        if (!name) return;
        api('ApplyPreset?name=' + encodeURIComponent(name), 'POST').then(fill).then(() => Dashboard.alert('Preset applied and saved.'))
            .catch((e) => Dashboard.alert('Could not apply the preset: ' + errorText(e)))
            .finally(() => { ev.target.value = ''; });
    });

    $('#OroroBaseUrlMode').addEventListener('change', (ev) => {
        $('#OroroCustomUrlContainer').style.display = ev.target.value === 'Custom' ? '' : 'none';
    });

    $('#OroroPreviewBtn').addEventListener('click', () => {
        const out = $('#OroroPreview');
        out.textContent = 'Saving and counting… (the first time this downloads the Ororo catalogue, a few seconds)';
        save().then(() => api('Preview')).then((p) => {
            if (!p.ok) { out.textContent = p.message; return; }
            const parts = [];
            const ownedNote = (k) => (k.owned ? `, ${k.owned} skipped because you already have them` : '');
            if (p.movies) parts.push(`Movies: ${p.movies.selected} of ${p.movies.catalog} selected (${p.movies.matching} match the filters${ownedNote(p.movies)}), ${p.movies.toAdd} to add.`);
            if (p.shows) parts.push(`Shows: ${p.shows.selected} of ${p.shows.catalog} selected (${p.shows.matching} match the filters${ownedNote(p.shows)}), ${p.shows.toAdd} to add` +
                (p.shows.episodeEstimate != null ? `, about ${p.shows.episodeEstimate} episodes.` : '.'));
            const toAdd = (p.movies ? p.movies.toAdd : 0) + (p.shows ? p.shows.toAdd : 0);
            if (p.maxTitlesPerRun > 0 && toAdd > p.maxTitlesPerRun) parts.push(`At ${p.maxTitlesPerRun} new titles per run, the first sync takes about ${Math.ceil(toAdd / p.maxTitlesPerRun)} runs.`);
            out.innerHTML = parts.map(esc).join('<br>');
        }).catch((e) => { out.textContent = 'Preview failed: ' + errorText(e); });
    });

    let searchTimer = null;
    $('#OroroSearch').addEventListener('input', (ev) => {
        clearTimeout(searchTimer);
        const q = ev.target.value.trim();
        searchTimer = setTimeout(() => {
            if (q.length < 2) { $('#OroroHits').innerHTML = ''; return; }
            api('Search?q=' + encodeURIComponent(q)).then((hits) => {
                $('#OroroHits').innerHTML = (Array.isArray(hits) ? hits : []).map((h, i) =>
                    `<div>${esc(h.kind)}: ${esc(h.name)} ${h.year ? '(' + esc(h.year) + ')' : ''}
                     <button is="emby-button" type="button" class="raised" data-add="alwaysInclude" data-i="${i}">Always include</button>
                     <button is="emby-button" type="button" class="raised" data-add="alwaysExclude" data-i="${i}">Never include</button></div>`).join('') || '<em>No matches.</em>';
                $('#OroroHits').hits = hits;
            }).catch((e) => { $('#OroroHits').textContent = errorText(e); });
        }, 300);
    });

    view.addEventListener('click', (ev) => {
        const add = ev.target.closest('[data-add]');
        if (add) {
            const hit = ($('#OroroHits').hits || [])[Number(add.getAttribute('data-i'))];
            if (!hit) return;
            const which = add.getAttribute('data-add');
            const other = which === 'alwaysInclude' ? 'alwaysExclude' : 'alwaysInclude';
            const same = (t) => t.kind === hit.kind && t.id === hit.id;
            config[other] = (config[other] || []).filter((t) => !same(t));
            config[which] = (config[which] || []).filter((t) => !same(t)).concat([{ kind: hit.kind, id: hit.id, name: hit.name }]);
            renderOverrides();
            return;
        }
        const remove = ev.target.closest('[data-remove]');
        if (remove) {
            const which = remove.getAttribute('data-remove');
            config[which].splice(Number(remove.getAttribute('data-i')), 1);
            renderOverrides();
        }
    });

    $('#OroroCreateLibraries').addEventListener('click', () => {
        Dashboard.showLoadingMsg();
        save().then(() => api('CreateLibraries', 'POST')).then((r) => {
            Dashboard.hideLoadingMsg();
            const created = (r.created || []).join(', ');
            const existing = (r.existing || []).join(', ');
            Dashboard.alert((created ? 'Created: ' + created + '. ' : '') + (existing ? 'Already there: ' + existing + '. ' : '') + 'Now press Sync now (or wait for the nightly sync at 03:00).\n\nThen restart your Jellyfin apps (e.g. Wholphin: force stop and reopen) so the new libraries appear in their menus.');
            return loadStatus();
        }).catch((e) => failMessage(e).then((msg) => {
            Dashboard.hideLoadingMsg();
            Dashboard.alert('Could not create the libraries: ' + msg);
        }));
    });

    $('#OroroSyncNow').addEventListener('click', () => {
        const unlimited = (config.enableMovies && config.movies && config.movies.limit == null)
            || (config.enableShows && config.shows && config.shows.limit == null);
        const firstRun = !lastStatus || (lastStatus.movies + lastStatus.shows === 0);
        if (unlimited && firstRun && !window.confirm(
            'No limit is set, so this syncs the whole Ororo catalogue (about 8,000 movies and 4,000 shows), '
            + (config.maxTitlesPerRun > 0 ? config.maxTitlesPerRun + ' new titles per night' : 'all at once') + '.\n\n'
            + 'On a small NAS, cancel and pick the "Small NAS" preset under What to sync. Continue anyway?')) {
            return;
        }
        api('SyncNow', 'POST').then(() => { Dashboard.alert('Sync queued. Progress shows under Dashboard → Scheduled Tasks.'); setTimeout(loadStatus, 3000); })
            .catch((e) => Dashboard.alert('Could not queue the sync: ' + errorText(e)));
    });

    $('#OroroAccept').addEventListener('click', () => {
        api('AcceptCatalog', 'POST').then(loadStatus).catch((e) => Dashboard.alert(errorText(e)));
    });

    view.addEventListener('viewshow', load);
}
