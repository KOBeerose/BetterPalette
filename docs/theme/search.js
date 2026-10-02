/* BetterPalette manual: ⌘K search, theme and platform switches, the "On this page" scroll-spy,
   the mobile page list and copy buttons. Copied to docs/site/ by scripts/build-docs.sh.
   No external requests; works from file:// (the index is a <script>, not a fetch). */
(function () {
  'use strict';
  var root = document.documentElement;
  var reduceMotion = window.matchMedia && matchMedia('(prefers-reduced-motion: reduce)').matches;

  function store(key, value) {
    try { if (value == null) localStorage.removeItem(key); else localStorage.setItem(key, value); } catch (e) {}
  }
  function stored(key) {
    try { return localStorage.getItem(key); } catch (e) { return null; }
  }
  function $all(sel, el) { return Array.prototype.slice.call((el || document).querySelectorAll(sel)); }

  /* ------------------------------------------------------------ theme */

  var darkQuery = window.matchMedia ? matchMedia('(prefers-color-scheme: dark)') : null;
  function applyTheme(pref) {
    if (pref !== 'light' && pref !== 'dark') pref = 'system';
    root.setAttribute('data-theme-pref', pref);
    root.setAttribute('data-theme', pref === 'system' ? (darkQuery && darkQuery.matches ? 'dark' : 'light') : pref);
  }
  $all('[data-set-theme]').forEach(function (b) {
    b.addEventListener('click', function () {
      var pref = b.getAttribute('data-set-theme');
      store('bp-theme', pref === 'system' ? null : pref);
      applyTheme(pref);
    });
  });
  if (darkQuery) {
    var onSystem = function () { if (root.getAttribute('data-theme-pref') === 'system') applyTheme('system'); };
    if (darkQuery.addEventListener) darkQuery.addEventListener('change', onSystem); else if (darkQuery.addListener) darkQuery.addListener(onSystem);
  }

  /* ------------------------------------------------------------ platform */

  function applyPlatform(p) {
    if (p !== 'mac' && p !== 'windows') return;
    root.setAttribute('data-platform', p);
    $all('[data-set-platform]').forEach(function (b) { b.setAttribute('aria-pressed', String(b.getAttribute('data-set-platform') === p)); });
    if (spy) spy.refresh();
  }
  $all('[data-set-platform]').forEach(function (b) {
    b.addEventListener('click', function () {
      var p = b.getAttribute('data-set-platform');
      store('bp-platform', p);
      applyPlatform(p);
    });
  });
  function syncPressed() {
    var pref = root.getAttribute('data-theme-pref');
    $all('[data-set-theme]').forEach(function (b) { b.setAttribute('aria-pressed', String(b.getAttribute('data-set-theme') === pref)); });
    var p = root.getAttribute('data-platform');
    $all('[data-set-platform]').forEach(function (b) { b.setAttribute('aria-pressed', String(b.getAttribute('data-set-platform') === p)); });
  }
  new MutationObserver(syncPressed).observe(root, { attributes: true, attributeFilter: ['data-theme-pref', 'data-platform'] });
  syncPressed();
  // another tab changed a setting
  window.addEventListener('storage', function (e) {
    if (e.key === 'bp-theme') applyTheme(e.newValue);
    if (e.key === 'bp-platform') applyPlatform(e.newValue);
  });

  /* ------------------------------------------------------------ sidebar: mobile drawer, scroll position */

  var nav = document.getElementById('nav');
  var toggle = document.querySelector('[data-nav-toggle]');
  function setNav(open) {
    root.classList.toggle('nav-open', open);
    if (toggle) {
      toggle.setAttribute('aria-expanded', String(open));
      toggle.setAttribute('aria-label', open ? 'Close the page list' : 'Open the page list');
    }
  }
  if (toggle) toggle.addEventListener('click', function () { setNav(!root.classList.contains('nav-open')); });
  $all('[data-nav-close]').forEach(function (el) { el.addEventListener('click', function () { setNav(false); }); });
  if (nav) {
    var saveNav = function () { try { sessionStorage.setItem('bp-nav', String(nav.scrollTop)); } catch (e) {} };
    nav.addEventListener('click', function (e) { if (e.target.closest('a')) { saveNav(); setNav(false); } });
    window.addEventListener('pagehide', saveNav);
    var active = nav.querySelector('a.active');
    if (active) {
      var a = active.getBoundingClientRect(), n = nav.getBoundingClientRect();
      if (a.top < n.top || a.bottom > n.bottom) nav.scrollTop += a.top - n.top - n.height / 3;
    }
  }

  /* ------------------------------------------------------------ "On this page" scroll-spy */

  var spy = (function () {
    var tocNav = document.querySelector('.toc-nav');
    if (!tocNav) return null;
    var indicator = tocNav.querySelector('.toc-ind');
    var links = $all('a', tocNav);
    var items = links.map(function (a) {
      return { link: a, heading: document.getElementById(decodeURIComponent(a.getAttribute('href').slice(1))) };
    }).filter(function (it) { return it.heading; });
    var current = null, locked = null, lockTimer = 0, queued = false;

    function visible(el) { return el.offsetParent !== null || el.getClientRects().length > 0; }
    function place(link) {
      if (!indicator) return;
      if (!link) { indicator.style.opacity = '0'; return; }
      indicator.style.transform = 'translateY(' + link.offsetTop + 'px)';
      indicator.style.height = link.offsetHeight + 'px';
      indicator.style.opacity = '1';
    }
    function setActive(it) {
      if (it === current) return;
      if (current) current.link.classList.remove('active');
      current = it;
      if (it) {
        it.link.classList.add('active');
        // keep the active entry in view when the list itself scrolls
        var box = tocNav.parentElement, r = it.link.getBoundingClientRect(), b = box.getBoundingClientRect();
        if (r.top < b.top + 40 || r.bottom > b.bottom - 20) box.scrollTop += r.top - b.top - b.height / 2;
      }
      place(it && it.link);
    }
    function compute() {
      queued = false;
      if (locked) return;
      var shown = items.filter(function (it) { return visible(it.heading) && visible(it.link); });
      if (!shown.length) return setActive(null);
      var line = Math.min(140, window.innerHeight * 0.3), pick = null;
      for (var i = 0; i < shown.length; i++) {
        if (shown[i].heading.getBoundingClientRect().top <= line) pick = shown[i]; else break;
      }
      if (!pick) pick = shown[0];
      // at the very bottom, the last heading may never reach the line
      var doc = document.scrollingElement || root;
      if (doc.scrollTop > 0 && doc.scrollTop + window.innerHeight >= doc.scrollHeight - 4) {
        for (var j = shown.length - 1; j >= 0; j--) {
          if (shown[j].heading.getBoundingClientRect().top < window.innerHeight) { pick = shown[j]; break; }
        }
      }
      setActive(pick);
    }
    function queue() { if (!queued) { queued = true; requestAnimationFrame(compute); } }

    if ('IntersectionObserver' in window) {
      var io = new IntersectionObserver(queue, { rootMargin: '0px 0px -60% 0px', threshold: [0, 1] });
      items.forEach(function (it) { io.observe(it.heading); });
    }
    window.addEventListener('scroll', queue, { passive: true });
    window.addEventListener('resize', function () { place(current && current.link); queue(); });

    // clicking an entry: the indicator goes straight there while the page scrolls smoothly
    links.forEach(function (a) {
      a.addEventListener('click', function () {
        var it = items.filter(function (x) { return x.link === a; })[0];
        if (!it) return;
        locked = null; setActive(it); locked = it;
        clearTimeout(lockTimer);
        var unlock = function () { locked = null; clearTimeout(lockTimer); window.removeEventListener('scrollend', unlock); queue(); };
        window.addEventListener('scrollend', unlock);
        lockTimer = setTimeout(unlock, reduceMotion ? 50 : 1000);
      });
    });

    // first placement without the slide, then animate from here on
    if (indicator) indicator.style.transition = 'none';
    compute();
    requestAnimationFrame(function () { requestAnimationFrame(function () { if (indicator) indicator.style.transition = ''; }); });
    return { refresh: function () { current = null; compute(); } };
  })();
  if (document.fonts && document.fonts.ready && spy) document.fonts.ready.then(function () { spy.refresh(); });

  /* ------------------------------------------------------------ copy buttons on code blocks */

  $all('.code').forEach(function (block) {
    var code = block.querySelector('code');
    if (!code) return;
    var btn = document.createElement('button');
    btn.type = 'button'; btn.className = 'copy'; btn.textContent = 'Copy';
    btn.addEventListener('click', function () {
      var text = code.textContent, done = function () { btn.textContent = 'Copied'; setTimeout(function () { btn.textContent = 'Copy'; }, 1400); };
      if (navigator.clipboard && window.isSecureContext) {
        navigator.clipboard.writeText(text).then(done, function () { fallbackCopy(text); done(); });
      } else { fallbackCopy(text); done(); }
    });
    block.appendChild(btn);
  });
  function fallbackCopy(text) {
    var ta = document.createElement('textarea');
    ta.value = text; ta.setAttribute('readonly', ''); ta.style.position = 'fixed'; ta.style.opacity = '0';
    document.body.appendChild(ta); ta.select();
    try { document.execCommand('copy'); } catch (e) {}
    document.body.removeChild(ta);
  }

  /* ------------------------------------------------------------ ⌘K search */

  var dialog = document.getElementById('finder');
  var input = document.getElementById('finder-q');
  var list = document.getElementById('finder-list');
  if (!dialog || !input || !list) return;
  var results = [], selected = 0, loading = false;

  function loadIndex(then) {
    if (window.BP_SEARCH) return then();
    if (loading) return;
    loading = true;
    var s = document.createElement('script');
    s.src = 'search-index.js';
    s.onload = function () { loading = false; then(); };
    s.onerror = function () { loading = false; list.innerHTML = '<div class="none">The search index (search-index.js) is missing. Rebuild the manual.</div>'; };
    document.head.appendChild(s);
  }

  function esc(s) { return s.replace(/[&<>"]/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]; }); }
  function highlight(text, words) {
    var out = esc(text);
    words.forEach(function (w) {
      var re = new RegExp('(' + esc(w).replace(/[.*+?^${}()|[\]\\]/g, '\\$&') + ')', 'gi');
      out = out.replace(re, '\u0001$1\u0002');
    });
    return out.replace(/\u0001/g, '<mark>').replace(/\u0002/g, '</mark>');
  }
  function excerpt(text, words) {
    var low = text.toLowerCase(), at = -1;
    words.forEach(function (w) { var i = low.indexOf(w); if (i !== -1 && (at === -1 || i < at)) at = i; });
    if (at <= 0) return text.slice(0, 140);
    var start = Math.max(0, at - 36);
    var sp = text.lastIndexOf(' ', start);
    start = sp > 0 && at - sp < 60 ? sp + 1 : start;
    return (start > 0 ? '… ' : '') + text.slice(start, start + 150);
  }

  function search(q) {
    var words = q.toLowerCase().split(/\s+/).filter(Boolean);
    var index = window.BP_SEARCH || [];
    if (!words.length) {
      return index.filter(function (e) { return !e.p; }).map(function (e) { return { e: e, words: [], group: e.s }; });
    }
    var phrase = words.join(' '), hits = [];
    index.forEach(function (e, n) {
      var t = e.t.toLowerCase(), p = e.p.toLowerCase(), x = e.x.toLowerCase(), score = 0;
      for (var i = 0; i < words.length; i++) {
        var w = words[i], s = 0;
        if (t.indexOf(w) === 0 || t.indexOf(' ' + w) !== -1) s = 10;
        else if (t.indexOf(w) !== -1) s = 6;
        else if (p.indexOf(w) !== -1) s = 3;
        else if (x.indexOf(w) !== -1) s = 1;
        else return;
        score += s;
      }
      if (t.indexOf(phrase) !== -1) score += 8;
      if (!e.p) score += 2;
      hits.push({ e: e, words: words, score: score, n: n });
    });
    hits.sort(function (a, b) { return b.score - a.score || a.n - b.n; });
    return hits.slice(0, 40);
  }

  function render() {
    results = search(input.value);
    selected = 0;
    if (!results.length) {
      list.innerHTML = '<div class="none">No results for “' + esc(input.value.trim()) + '”</div>';
      input.removeAttribute('aria-activedescendant');
      return;
    }
    var html = '', group = null;
    results.forEach(function (r, i) {
      if (r.group && r.group !== group) { group = r.group; html += '<div class="group">' + esc(group) + '</div>'; }
      var e = r.e;
      html += '<a href="' + esc(e.u) + '" id="fr-' + i + '" role="option" data-i="' + i + '" aria-selected="' + (i === 0) + '">' +
        '<span class="t">' + highlight(e.t, r.words) + (e.p ? '<small>' + esc(e.p) + '</small>' : '') + '</span>' +
        (r.words.length || !e.p ? '<span class="x">' + highlight(r.words.length ? excerpt(e.x, r.words) : e.x.slice(0, 140), r.words) + '</span>' : '') +
        '</a>';
    });
    list.innerHTML = html;
    list.scrollTop = 0;
    input.setAttribute('aria-activedescendant', 'fr-0');
  }

  function select(i) {
    if (!results.length) return;
    selected = (i + results.length) % results.length;
    $all('a[role=option]', list).forEach(function (a) { a.setAttribute('aria-selected', String(+a.getAttribute('data-i') === selected)); });
    var el = document.getElementById('fr-' + selected);
    if (el) { el.scrollIntoView({ block: 'nearest' }); input.setAttribute('aria-activedescendant', el.id); }
  }

  function go(i) {
    var r = results[i];
    if (!r) return;
    close();
    location.href = r.e.u;
  }

  function open() {
    if (dialog.open) return;
    setNav(false);
    if (dialog.showModal) dialog.showModal(); else dialog.setAttribute('open', '');
    input.focus(); input.select();
    loadIndex(render);
  }
  function close() {
    if (!dialog.open) return;
    if (dialog.close) dialog.close(); else dialog.removeAttribute('open');
  }

  input.addEventListener('input', function () { loadIndex(render); });
  input.addEventListener('keydown', function (e) {
    var down = e.key === 'ArrowDown' || (e.ctrlKey && e.key === 'n');
    var up = e.key === 'ArrowUp' || (e.ctrlKey && e.key === 'p');
    if (down || up) { e.preventDefault(); select(selected + (down ? 1 : -1)); }
    else if (e.key === 'Enter') { e.preventDefault(); go(selected); }
    else if (e.key === 'Escape' && !dialog.showModal) { close(); }
  });
  list.addEventListener('mousemove', function (e) {
    var a = e.target.closest('a[role=option]');
    if (a && +a.getAttribute('data-i') !== selected) select(+a.getAttribute('data-i'));
  });
  list.addEventListener('click', function (e) {
    var a = e.target.closest('a[role=option]');
    if (a && !e.metaKey && !e.ctrlKey && !e.shiftKey) { e.preventDefault(); go(+a.getAttribute('data-i')); }
  });
  // a click on the backdrop lands on the dialog itself
  dialog.addEventListener('click', function (e) { if (e.target === dialog) close(); });

  $all('[data-open-search]').forEach(function (b) { b.addEventListener('click', open); });
  document.addEventListener('keydown', function (e) {
    var k = (e.key || '').toLowerCase();
    if (k === 'k' && (e.metaKey || e.ctrlKey) && !e.altKey && !e.shiftKey) {
      e.preventDefault();
      if (dialog.open) close(); else open();
      return;
    }
    if (e.key === 'Escape' && root.classList.contains('nav-open')) { setNav(false); return; }
    var t = e.target, typing = t && (t.isContentEditable || /^(input|textarea|select)$/i.test(t.tagName));
    if (e.key === '/' && !typing && !e.metaKey && !e.ctrlKey && !e.altKey) { e.preventDefault(); open(); }
  });
  // warm the index when the pointer heads for the search box
  $all('[data-open-search]').forEach(function (b) { b.addEventListener('pointerenter', function () { loadIndex(function () {}); }, { once: true }); });
})();
