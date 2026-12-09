(() => {
    const key = 'ysak-appearance';
    const root = document.documentElement;
    const allowed = { theme: ['cream','light','emerald','dark'], density: ['nano','mini','norm'],
        panelScheme: ['compact','rounded','square'], tooltips: ['true','false'] };
    function read() {
        const cookie = document.cookie.split('; ').find(s => s.startsWith(key + '='));
        let values = {};
        try { if (cookie) values = JSON.parse(decodeURIComponent(cookie.slice(key.length + 1))) || {}; } catch {}
        for (const [id, choices] of Object.entries(allowed))
            root.dataset[id] = choices.includes(values[id]) ? values[id] : choices[0];
    }
    function update() {
        const menu = document.querySelector('.appearance');
        if (!menu) return;
        for (const option of menu.querySelectorAll('[data-setting]')) {
            const id = option.dataset.setting;
            const active = root.dataset[id] === (option.dataset.value || 'true');
            option.classList.toggle('selected', active);
            option.setAttribute(id === 'tooltips' ? 'aria-checked' : 'aria-pressed', String(active));
            if (id === 'tooltips') option.querySelector('i').className = active ? 'ti ti-eye' : 'ti ti-eye-off';
        }
        const name = menu.querySelector('[data-setting=theme].selected').getAttribute('aria-label');
        document.getElementById('appearance-name').textContent = name + ' · ' + root.dataset.density.toUpperCase();
    }
    read();
    function restoreFragment() {
        const language = document.querySelector('a[data-language]');
        if (!language) return;
        const target = new URL(language.href);
        const page = target.searchParams.get('returnUrl').split('#')[0];
        target.searchParams.set('returnUrl', page + window.location.hash);
        language.href = target.href;
    }
    document.addEventListener('DOMContentLoaded', restoreFragment);
    window.addEventListener('hashchange', restoreFragment);
    document.addEventListener('DOMContentLoaded', update);
    window.addEventListener('focus', () => { read(); update(); });
    window.addEventListener('message', e => {
        if (e.origin === location.origin && e.data === key) { read(); update(); }
    });
    document.addEventListener('click', e => {
        const menu = document.querySelector('.appearance');
        if (!menu) return;
        const option = e.target.closest('button[data-setting]');
        if (!option || !menu.contains(option)) { if (!menu.contains(e.target)) menu.open = false; return; }
        const id = option.dataset.setting;
        root.dataset[id] = option.dataset.value || String(root.dataset.tooltips !== 'true');
        const settings = Object.fromEntries(Object.keys(allowed).map(k => [k, root.dataset[k]]));
        document.cookie = key + '=' + encodeURIComponent(JSON.stringify(settings)) + '; Path=/; Max-Age=31536000; SameSite=Strict';
        update();
        for (const frame of document.querySelectorAll('iframe')) frame.contentWindow.postMessage(key, location.origin);
    });
    document.addEventListener('keydown', e => {
        const menu = document.querySelector('.appearance[open]');
        if (e.key === 'Escape' && menu) { menu.open = false; menu.querySelector('summary').focus(); }
    });
})();
