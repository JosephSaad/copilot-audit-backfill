// Tooltips for chart marks (data-tip), the crosshair on line charts,
// the theme toggle, and the filter controls. No inline script: the CSP forbids it.
(function () {
  var tip = document.getElementById('tip');

  function show(e, text) {
    tip.textContent = text;
    tip.hidden = false;
    var x = e.clientX + 14, y = e.clientY + 14;
    var r = tip.getBoundingClientRect();
    if (x + r.width > window.innerWidth - 8) x = e.clientX - r.width - 14;
    if (y + r.height > window.innerHeight - 8) y = e.clientY - r.height - 14;
    tip.style.left = x + 'px';
    tip.style.top = y + 'px';
  }

  document.addEventListener('mousemove', function (e) {
    var t = e.target.closest ? e.target.closest('[data-tip]') : null;
    var svg = e.target.closest ? e.target.closest('svg.chart') : null;
    if (svg) {
      var cross = svg.querySelector('.cross');
      if (cross) {
        if (t && t.hasAttribute('data-x')) {
          cross.setAttribute('x1', t.getAttribute('data-x'));
          cross.setAttribute('x2', t.getAttribute('data-x'));
          cross.style.visibility = 'visible';
        } else { cross.style.visibility = 'hidden'; }
      }
    }
    // An information icon's text sits under the icon, not under the pointer.
    if (t && t.classList.contains('infob')) { if (tip.hidden || tip.textContent !== tipText(t)) showAt(t); }
    else if (t) show(e, t.getAttribute('data-tip'));
    else if (!(e.target.closest && e.target.closest('nav.side [data-what]'))) tip.hidden = true;   // the navigation shows its own
  });
  document.addEventListener('mouseleave', function () { tip.hidden = true; });

  // Information icons: the same tip on keyboard focus or a tap, under the icon and inside the window.
  // A glossary term's icon says, under the meaning, that selecting it gives the longer explanation and an example.
  function tipText(b) {
    return b.getAttribute('data-tip') + (b.hasAttribute('data-term') ? '\nSelect the icon for more and an example.' : '');
  }
  function showAt(b) {
    tip.textContent = tipText(b);
    tip.hidden = false;
    var r = b.getBoundingClientRect(), t = tip.getBoundingClientRect();
    var x = Math.max(8, Math.min(r.left, window.innerWidth - t.width - 8));
    var y = r.bottom + 6;
    if (y + t.height > window.innerHeight - 8) y = Math.max(8, r.top - t.height - 6);
    tip.style.left = x + 'px';
    tip.style.top = y + 'px';
  }
  document.querySelectorAll('button.infob').forEach(function (b) {
    b.addEventListener('focus', function () { showAt(b); });
    b.addEventListener('blur', function () { tip.hidden = true; });
    b.addEventListener('click', function (e) { e.preventDefault(); if (tip.hidden) showAt(b); else tip.hidden = true; });
    b.addEventListener('keydown', function (e) { if (e.key === 'Escape') tip.hidden = true; });
  });

  var toggle = document.getElementById('theme-toggle');
  if (toggle) toggle.addEventListener('click', function () {
    var root = document.documentElement;
    var dark = root.getAttribute('data-theme') === 'dark' ||
      (!root.getAttribute('data-theme') && window.matchMedia('(prefers-color-scheme: dark)').matches);
    var next = dark ? 'light' : 'dark';
    root.setAttribute('data-theme', next);
    try { localStorage.setItem('insights-theme', next); } catch (e) { }
  });

  // ---- The top bar -----------------------------------------------------------------------------
  // On a wide window the bar stays at the top while the page scrolls (site.css). Its height changes as it wraps (a
  // tagline, a header link, a narrower window), so it is measured into --top-bar: the list of reports, a section's
  // panel, a message pinned in a panel and a jump to a part of the page all start below it. It is pinned only once
  // measured (the bar-pinned class), so without script it scrolls away as it always did.
  var bar = document.querySelector('header.top');
  function barBottom() { return bar ? Math.max(0, Math.round(bar.getBoundingClientRect().bottom)) : 0; }
  if (bar) (function () {
    var root = document.documentElement, was = -1;
    function measure() {
      var h = Math.ceil(bar.getBoundingClientRect().height);
      if (h !== was && h > 0) { was = h; root.style.setProperty('--top-bar', h + 'px'); root.classList.add('bar-pinned'); }
    }
    measure();
    if (window.ResizeObserver) new ResizeObserver(measure).observe(bar);
    else window.addEventListener('resize', measure);
  })();

  // ---- A folded part on paper ----------------------------------------------------------------
  // A fold (details.fold, such as a person's whole record) prints open: opened for the print and closed again after,
  // as each browser prints a closed one empty, whatever the stylesheet says.
  (function () {
    var opened = [];
    window.addEventListener('beforeprint', function () {
      document.querySelectorAll('details.fold:not([open])').forEach(function (d) { d.open = true; opened.push(d); });
    });
    window.addEventListener('afterprint', function () {
      opened.forEach(function (d) { d.open = false; });
      opened = [];
    });
  })();

  // ---- Staying where you were ---------------------------------------------------------------
  // A save, a filter, a search, a sort or a page of a list loads the same page again: it opens where it was left, not
  // at its top. The place is kept when a form is sent or a link to this same page is followed, and put back when that
  // page loads (at the end of this file, once the tables are laid out). An address that names a place of its own wins:
  // ?focus=, or a #fragment, unless the fragment is the panel the form or link was in, which the server adds so that
  // the page returns to that panel without script. Back, Forward and Reload are left to the browser.
  var PLACE = 'insights-place', store = null;
  try { store = window.sessionStorage; store.getItem(PLACE); } catch (e) { store = null; }
  function samePath(a, b) { return (a.replace(/\/+$/, '') || '/') === (b.replace(/\/+$/, '') || '/'); }
  // The panel a form or link is in: a report or Admin panel, or on a Workbench page the form or card with an id.
  function panelOf(el) { var p = el && el.closest ? el.closest('section.panel[id], .wb form[id], .wb .card[id]') : null; return p ? p.id : ''; }
  function keepPlace(panel) {
    if (!store) return;
    var side = document.querySelector('nav.side');
    try {
      store.setItem(PLACE, JSON.stringify({ p: location.pathname, x: window.scrollX, y: window.scrollY, n: side ? side.scrollTop : 0, a: panel || '', t: Date.now() }));
    } catch (e) { }
  }
  // After the forms' own listeners (a question the person answered No to stops the form, and nothing is kept).
  document.addEventListener('submit', function (e) {
    if (e.defaultPrevented || !e.target || e.target.tagName !== 'FORM') return;
    keepPlace(panelOf(e.target));
  });
  document.addEventListener('click', function (e) {
    var a = e.target.closest ? e.target.closest('a[href]') : null;
    if (!a || e.defaultPrevented || e.button !== 0 || e.ctrlKey || e.metaKey || e.shiftKey || e.altKey) return;
    if ((a.target && a.target !== '_self') || a.hasAttribute('download') || a.origin !== location.origin) return;
    if (!samePath(a.pathname, location.pathname) || /[?&]handler=/.test(a.search)) return;   // another page, or a file to download
    var panel = panelOf(a);
    if (a.hash && a.hash !== '#' + panel) return;   // a place of its own on the page
    keepPlace(panel);
  });
  // A box that sends its form when changed: as a button would, so the form's own checks and the place kept apply.
  function send(form) {
    if (form.requestSubmit) form.requestSubmit();
    else { keepPlace(panelOf(form)); form.submit(); }
  }
  document.querySelectorAll('select[data-autosubmit]').forEach(function (s) {
    s.addEventListener('change', function () { if (s.form) send(s.form); });
  });
  /* A filter chip above a list keeps the search typed and the sort chosen: the chips are links to this page with
     one filter changed, and the list's own form holds the search and the sort. */
  document.querySelectorAll('form.pager').forEach(function (form) {
    var q = form.querySelector('input[name="q"]');
    var search = q && q.defaultValue ? q.defaultValue : '', sorted = new URLSearchParams(location.search).get('s') || '';
    if (!search && !sorted) return;
    var row = form.previousElementSibling;
    while (row && (row.tagName === 'P' || row.tagName === 'DIV') && row.classList.contains('sub')) {
      row.querySelectorAll('a[href]').forEach(function (a) {
        var u;
        try { u = new URL(a.getAttribute('href'), location.href); } catch (e) { return; }
        if (u.origin !== location.origin || u.pathname !== location.pathname) return;
        if (search && !u.searchParams.has('q')) u.searchParams.set('q', search);
        if (sorted && !u.searchParams.has('s')) u.searchParams.set('s', sorted);
        a.setAttribute('href', u.pathname + u.search + u.hash);
      });
      row = row.previousElementSibling;
    }
  });
  document.querySelectorAll('select[data-navigate]').forEach(function (s) {
    s.addEventListener('change', function () {
      if (!s.value) return;
      var to = document.createElement('a');
      to.href = s.value;
      if (to.origin === location.origin && samePath(to.pathname, location.pathname)) keepPlace('');
      location.href = s.value;
    });
  });
  // A report subscription (My subscriptions): daily only for a period of up to 30 days, and only the day box the
  // frequency uses is shown. Without script every box shows and the server checks the same.
  document.querySelectorAll('form[data-subscribe]').forEach(function (f) {
    var days = f.querySelector('select[name=days]'), freq = f.querySelector('select[name=frequency]');
    var dow = f.querySelector('select[name=dayOfWeek]'), dom = f.querySelector('select[name=dayOfMonth]');
    if (!freq) return;
    // A list (a seat report) has no period to choose: it may come daily.
    function sync() {
      var d = days ? parseInt(days.value, 10) : 30, daily = d > 0 && d <= 30;
      var opt = freq.querySelector('option[value=Daily]');
      if (opt) { opt.disabled = !daily; if (!daily && freq.value === 'Daily') freq.value = 'Weekly'; }
      if (dow && dow.closest('label')) dow.closest('label').hidden = freq.value !== 'Weekly';
      if (dom && dom.closest('label')) dom.closest('label').hidden = freq.value !== 'Monthly';
    }
    if (days) days.addEventListener('change', sync);
    freq.addEventListener('change', sync);
    sync();
  });
  // A period or two dates of one's own, not both (a manager's own lists): giving both dates empties the Period box,
  // choosing a period clears the dates. Without script the dates are used in place of the period when given.
  document.querySelectorAll('form[data-period-or]').forEach(function (f) {
    var d = f.querySelector('select[name=d]'), from = f.querySelector('input[name=from]'), to = f.querySelector('input[name=to]');
    if (!d || !from || !to) return;
    function dates() { if (from.value && to.value) d.value = ''; }
    from.addEventListener('change', dates);
    to.addEventListener('change', dates);
    d.addEventListener('change', function () { if (d.value) { from.value = ''; to.value = ''; } });
  });
  // A box that takes a person (PersonBox): nothing is asked until three letters are typed, then, a quarter of a second
  // after the typing stops, the people whose first name, last name or email address begins with them are offered in
  // the box's own list (role=listbox), each with their department and address. The browser's own list (a datalist)
  // kept only the names that begin with what was typed, so a last name or an address found nothing. Arrow keys move
  // through the list, Enter or a click chooses, Escape closes it. Choosing one fills in the sign-in. A sign-in typed in
  // full needs no search.
  document.querySelectorAll('input[data-lookup][aria-controls]').forEach(function (box) {
    var list = document.getElementById(box.getAttribute('aria-controls'));
    var min = parseInt(box.getAttribute('data-min'), 10) || 3;
    // rows are the people offered for the words in shown; asked is the last search sent.
    var timer = null, asked = '', shown = '', rows = [], active = -1;
    if (!list) return;
    function words() { return box.value.replace(/\s+/g, ' ').trim(); }
    function show() { list.hidden = false; box.setAttribute('aria-expanded', 'true'); mark(-1); }
    function close() {
      list.hidden = true; active = -1;
      box.setAttribute('aria-expanded', 'false'); box.removeAttribute('aria-activedescendant');
    }
    function mark(i) {
      var items = list.querySelectorAll('[role=option]');
      active = i;
      for (var k = 0; k < items.length; k++) {
        items[k].classList.toggle('active', k === i);
        items[k].setAttribute('aria-selected', k === i ? 'true' : 'false');
      }
      if (i >= 0 && items[i]) { box.setAttribute('aria-activedescendant', items[i].id); items[i].scrollIntoView({ block: 'nearest' }); }
      else box.removeAttribute('aria-activedescendant');
    }
    function pick(i) {
      if (!rows[i]) return;
      box.value = rows[i].value; asked = box.value;
      close();
    }
    function offer(found, q) {
      rows = found || []; shown = q;
      while (list.firstChild) list.removeChild(list.firstChild);
      rows.forEach(function (r, i) {
        var o = document.createElement('span');
        o.className = 'lookup-item'; o.id = list.id + '-' + i;
        o.setAttribute('role', 'option'); o.setAttribute('aria-selected', 'false');
        var n = document.createElement('span'); n.className = 'lookup-name'; n.textContent = r.name || r.label || r.value;
        o.appendChild(n);
        if (r.detail) { var d = document.createElement('span'); d.className = 'lookup-detail'; d.textContent = r.detail; o.appendChild(d); }
        // mousedown, not click: the box keeps the focus, so its blur does not close the list first.
        o.addEventListener('mousedown', function (e) { e.preventDefault(); pick(i); });
        list.appendChild(o);
      });
      if (!rows.length) {
        var none = document.createElement('span');
        none.className = 'lookup-none'; none.textContent = 'No one found. Try a last name or the start of an email address.';
        list.appendChild(none);
      }
      show();
    }
    // Once the words change, the people offered for the old ones go at once, so Enter cannot choose one of them while
    // the new search is on its way; and a reply is shown only if the box still holds the words it answers.
    box.addEventListener('input', function () {
      var q = words();
      window.clearTimeout(timer);
      if (q !== shown) { rows = []; shown = ''; close(); }
      if (q.replace(/[^0-9A-Za-z\u00C0-\uFFFF]/g, '').length < min) { asked = ''; return; }
      if (q === shown) return;
      timer = window.setTimeout(function () {
        asked = q;
        fetch(box.getAttribute('data-lookup') + '&q=' + encodeURIComponent(q), { credentials: 'same-origin', headers: { 'Accept': 'application/json' } })
          .then(function (r) { return r.ok ? r.json() : []; })
          .then(function (found) { if (asked === q && words() === q && document.activeElement === box) offer(found, q); })
          .catch(function () { });
      }, 250);
    });
    box.addEventListener('keydown', function (e) {
      // A closed list opens again with the down arrow: the same people if the words are the same, else a new search.
      if (list.hidden) {
        if (e.key !== 'ArrowDown') return;
        e.preventDefault();
        if (rows.length && words() === shown) show();
        else { shown = ''; asked = ''; box.dispatchEvent(new Event('input')); }
        return;
      }
      if (e.key === 'ArrowDown') { e.preventDefault(); if (rows.length) mark((active + 1) % rows.length); }
      else if (e.key === 'ArrowUp') { e.preventDefault(); if (rows.length) mark(active <= 0 ? rows.length - 1 : active - 1); }
      else if (e.key === 'Enter' && active >= 0) { e.preventDefault(); pick(active); }
      else if (e.key === 'Escape') { e.preventDefault(); close(); }
    });
    box.addEventListener('blur', function () { window.setTimeout(close, 150); });
  });
  // A box with the browser's own list (a datalist), for a group's name: the same search, its matches offered there.
  document.querySelectorAll('input[data-lookup][list]').forEach(function (box) {
    var list = document.getElementById(box.getAttribute('list'));
    var min = parseInt(box.getAttribute('data-min'), 10) || 3;
    var timer = null, asked = '';
    if (!list) return;
    function offer(rows) {
      while (list.firstChild) list.removeChild(list.firstChild);
      rows.forEach(function (r) {
        var o = document.createElement('option');
        o.value = r.value; o.label = r.label; o.textContent = r.label;
        list.appendChild(o);
      });
    }
    box.addEventListener('input', function () {
      var q = box.value.replace(/\s+/g, ' ').trim();
      window.clearTimeout(timer);
      if (q.replace(/[^0-9A-Za-z\u00C0-\uFFFF]/g, '').length < min) { asked = ''; offer([]); return; }
      // Choosing a name puts its sign-in in the box: that is an answer, not a search.
      for (var i = 0; i < list.options.length; i++) if (list.options[i].value === box.value) return;
      if (q === asked) return;
      timer = window.setTimeout(function () {
        asked = q;
        fetch(box.getAttribute('data-lookup') + '&q=' + encodeURIComponent(q), { credentials: 'same-origin', headers: { 'Accept': 'application/json' } })
          .then(function (r) { return r.ok ? r.json() : []; })
          .then(function (rows) { if (asked === q) offer(rows); })
          .catch(function () { });
      }, 250);
    });
  });
  document.querySelectorAll('[data-print]').forEach(function (b) {
    b.addEventListener('click', function () { window.print(); });
  });
  document.querySelectorAll('form[data-confirm]').forEach(function (f) {
    f.addEventListener('submit', function (e) { if (!window.confirm(f.getAttribute('data-confirm'))) e.preventDefault(); });
  });
  // Column headers sort a table in the page: by each cell's data-v when it has one (numbers,
  // dates), else by a number at the start of its text ("45%", "$1,200"), else by its text. Numbers and
  // dates open largest or latest first, text A to Z; a second click reverses. Rows marked data-keep stay last.
  function key(td) {
    if (!td) return { n: null, t: '' };
    var v = td.getAttribute('data-v');
    if (v !== null && v !== '') return { n: parseFloat(v), t: v };
    var t = td.textContent.trim();
    // A leading arrow carries the sign of a change ("▼ 12%" is -12); so does a minus, plain or typographic.
    var m = /^([\u25B2\u25BC\u2191\u2193]?)\s*([-+\u2212]?)\s*[$\u20AC\u00A3]?\s?(\d[\d,]*(\.\d+)?)/.exec(t);
    var n = m ? parseFloat(m[3].replace(/,/g, '')) : null;
    if (m && (m[1] === '\u25BC' || m[1] === '\u2193' || m[2] === '-' || m[2] === '\u2212')) n = -n;
    return { n: n, t: t.toLowerCase() };
  }
  document.querySelectorAll('table.sortable').forEach(function (table) {
    var heads = table.tHead.rows[0].cells;
    Array.prototype.forEach.call(heads, function (th, col) {
      var b = th.querySelector('button.sort');
      if (!b) return;
      b.addEventListener('click', function () {
        var body = table.tBodies[0];
        var rows = Array.prototype.slice.call(body.rows);
        var keep = rows.filter(function (r) { return r.hasAttribute('data-keep'); });
        rows = rows.filter(function (r) { return !r.hasAttribute('data-keep'); });
        var keys = rows.map(function (r) { return key(r.cells[col]); });
        var filled = keys.filter(function (k) { return k.t !== '' && k.t !== '—'; });
        var numeric = filled.length > 0 && filled.every(function (k) { return k.n !== null && !isNaN(k.n); });
        var was = th.getAttribute('aria-sort');
        var desc = was ? was === 'ascending' : numeric;
        var order = rows.map(function (r, i) { return { r: r, k: keys[i], i: i }; });
        order.sort(function (a, b) {
          var x, y, c;
          if (numeric) {
            x = isNaN(a.k.n) || a.k.n === null ? -Infinity : a.k.n;
            y = isNaN(b.k.n) || b.k.n === null ? -Infinity : b.k.n;
            c = x < y ? -1 : x > y ? 1 : 0;
          } else c = a.k.t.localeCompare(b.k.t, undefined, { numeric: true, sensitivity: 'base' });
          return (desc ? -c : c) || a.i - b.i;
        });
        order.forEach(function (o) { body.appendChild(o.r); });
        keep.forEach(function (r) { body.appendChild(r); });
        Array.prototype.forEach.call(heads, function (h) { h.removeAttribute('aria-sort'); });
        th.setAttribute('aria-sort', desc ? 'descending' : 'ascending');
        if (table.showPage) table.showPage(1);
      });
    });
  });

  // The start page's areas: a card opens its reports in a window, closed by Escape, its × or a click outside.
  // Without script, or a browser without <dialog>, the card is a link to the area's first report.
  document.querySelectorAll('a[data-dialog]').forEach(function (a) {
    var d = document.getElementById(a.getAttribute('data-dialog'));
    if (!d || typeof d.showModal !== 'function') return;
    a.addEventListener('click', function (e) { e.preventDefault(); d.showModal(); var l = d.querySelector('ul a'); if (l) l.focus(); });
    var x = d.querySelector('.pclose');
    if (x) x.addEventListener('click', function () { d.close(); });
    d.addEventListener('click', function (e) {
      var r = d.getBoundingClientRect();
      if (e.clientX < r.left || e.clientX > r.right || e.clientY < r.top || e.clientY > r.bottom) d.close();
    });
    d.addEventListener('close', function () { a.focus(); });
  });

  // A table of more than a page of rows shows one page at a time, 50 rows as the server's lists do. Rows marked
  // data-keep (a total) stay on every page. Hidden rows are only off the screen: printing shows every row.
  document.querySelectorAll('table[data-page-size]').forEach(function (table) {
    var size = parseInt(table.getAttribute('data-page-size'), 10) || 50;
    var bar = document.createElement('nav');   // the same element, place and look as a list paged on the server
    bar.className = 'tpager';
    bar.setAttribute('aria-label', 'Pages');
    var wrap = table.closest('.table-wrap') || table;
    wrap.parentNode.insertBefore(bar, wrap.nextSibling);
    function link(text, page, on) {
      var a = document.createElement('button');
      a.type = 'button';
      a.className = on ? 'on' : '';
      a.textContent = text;
      if (on) a.setAttribute('aria-current', 'page');
      a.addEventListener('click', function () { table.showPage(page); wrap.scrollIntoView({ block: 'nearest' }); });
      return a;
    }
    table.showPage = function (page) {
      var rows = Array.prototype.filter.call(table.tBodies[0].rows, function (r) { return !r.hasAttribute('data-keep'); });
      var pages = Math.max(1, Math.ceil(rows.length / size));
      page = Math.min(Math.max(1, page), pages);
      rows.forEach(function (r, i) { r.classList.toggle('pg-off', i < (page - 1) * size || i >= page * size); });
      bar.textContent = '';
      var info = document.createElement('span');
      info.className = 'muted';
      info.textContent = ((page - 1) * size + 1).toLocaleString() + '–' + Math.min(page * size, rows.length).toLocaleString() + ' of ' + rows.length.toLocaleString();
      bar.appendChild(info);
      if (page > 1) bar.appendChild(link('‹ Previous', page - 1, false));
      // The first, the last, and the pages around this one.
      var shown = 0;
      for (var p = 1; p <= pages; p++) {
        if (p === 1 || p === pages || Math.abs(p - page) <= 2) { bar.appendChild(link(String(p), p, p === page)); shown = p; }
        else if (shown === p - 1) { var gap = document.createElement('span'); gap.className = 'muted'; gap.textContent = '…'; bar.appendChild(gap); }
      }
      if (page < pages) bar.appendChild(link('Next ›', page + 1, false));
    };
    table.showPage(1);
  });

  // Admin › Reports shown: a section's own box ticks or clears every report in it, and follows them.
  document.querySelectorAll('.card.pick').forEach(function (card) {
    var all = card.querySelector('input[data-all]');
    var boxes = card.querySelectorAll('input[name="show"]');
    if (!all) return;
    all.addEventListener('change', function () { Array.prototype.forEach.call(boxes, function (b) { b.checked = all.checked; }); });
    Array.prototype.forEach.call(boxes, function (b) {
      b.addEventListener('change', function () { all.checked = Array.prototype.every.call(boxes, function (x) { return x.checked; }); });
    });
  });

  // ---- The gear (Admin) and Help ------------------------------------------------------------
  // Each opens without script (a disclosure). With script, opening one closes the other, and Escape or a click
  // elsewhere closes it, with the keyboard put back on its button.
  var pops = Array.prototype.slice.call(document.querySelectorAll('details.pop'));
  pops.forEach(function (d) {
    d.addEventListener('toggle', function () {
      if (d.open) pops.forEach(function (o) { if (o !== d) o.open = false; });
    });
    d.addEventListener('keydown', function (e) {
      if (e.key === 'Escape' && d.open) { d.open = false; d.querySelector('summary').focus(); e.stopPropagation(); }
    });
  });
  if (pops.length) document.addEventListener('click', function (e) {
    pops.forEach(function (d) { if (d.open && !d.contains(e.target)) d.open = false; });
  });

  // ---- The navigation ----------------------------------------------------------------------
  var nav = document.querySelector('nav.side');
  if (nav) (function () {
    var grps = Array.prototype.slice.call(nav.querySelectorAll('.grp'));
    function fold(g, open) {
      g.classList.toggle('open', open);
      g.querySelector('.gname').setAttribute('aria-expanded', open ? 'true' : 'false');
    }
    // A narrow window: one button shows or hides the sections.
    var tog = nav.querySelector('.navtog');
    if (tog) tog.addEventListener('click', function (e) {
      e.stopPropagation();
      var on = !nav.classList.contains('shown');
      nav.classList.toggle('shown', on);
      tog.setAttribute('aria-expanded', on ? 'true' : 'false');
    });

    // A click on a section opens it, or folds it if it is open, and changes nothing else: the row clicked stays where
    // it is, under the pointer (folding the section above it would move it away). Every page starts with the section
    // it belongs to open and the rest folded, a page come back to with Back too; nothing is remembered between pages.
    // Where the list scrolls on its own, folding a section near its end would pull the rows down (there is less to
    // scroll): the list's scroll is put back so the row clicked stays put, with room left under the last section if needed.
    var room = document.createElement('div');
    room.setAttribute('aria-hidden', 'true');
    nav.appendChild(room);
    function steady(row, was) {
      if (getComputedStyle(nav).overflowY !== 'auto') return;   // a narrow window: the list is part of the page, and nothing above the row changes
      var left = row.getBoundingClientRect().top - was;
      if (Math.abs(left) > 0.5) {
        nav.scrollTop += left;
        left = row.getBoundingClientRect().top - was;
        if (left > 0.5) {   // nothing left to scroll: make room under the last section, then scroll
          room.style.height = (room.offsetHeight + left + nav.clientHeight) + 'px';
          nav.scrollTop += left;
        }
      }
      // No more room than the scroll position needs.
      var need = nav.scrollTop + nav.clientHeight - (nav.scrollHeight - room.offsetHeight);
      room.style.height = Math.max(0, Math.ceil(need)) + 'px';
    }
    grps.forEach(function (g) {
      var b = g.querySelector('.gname');
      b.addEventListener('click', function (e) {
        e.stopPropagation();
        close(false);
        var was = b.getBoundingClientRect().top;
        fold(g, !g.classList.contains('open'));
        steady(b, was);
      });
    });
    window.addEventListener('pageshow', function (e) {
      if (!e.persisted) return;
      close(false);
      // The start page shows the most used as shortcuts, so that section stays folded there too.
      grps.forEach(function (g) { fold(g, g.classList.contains('here')); });
      var f = document.getElementById('nav-find');
      if (f && f.value) { f.value = ''; f.dispatchEvent(new Event('input')); }
    });

    // "About these reports" opens the section's panel. Escape, its close button or a click elsewhere closes it.
    var shown = null, at = [0, 0];
    // A scroll closes the panel: a real one, not the last event of a scroll that ended before it opened.
    function scrolled() { if (shown && (Math.abs(window.scrollY - at[0]) > 2 || Math.abs(nav.scrollTop - at[1]) > 2)) close(false); }
    function close(focus) {
      if (!shown) return;
      var b = shown.querySelector('.gabout');
      shown.querySelector('.gpanel').hidden = true;
      b.setAttribute('aria-expanded', 'false');
      shown = null;
      if (focus) b.focus({ preventScroll: true });
    }
    grps.forEach(function (g) {
      var b = g.querySelector('.gabout'), panel = g.querySelector('.gpanel');
      if (!b || !panel) return;   // Your most used has no panel: its reports are described in their own sections
      b.addEventListener('click', function (e) {
        e.stopPropagation();
        var mine = shown === g;
        close(false);
        if (mine) return;
        tip.hidden = true;
        at = [window.scrollY, nav.scrollTop];
        panel.hidden = false;
        // Beside the section it belongs to, level with its name, and wholly inside the window.
        if (window.innerWidth > 900) {
          var top = g.getBoundingClientRect().top, h = panel.getBoundingClientRect().height;
          panel.style.top = Math.max(barBottom() + 8, Math.min(top, window.innerHeight - h - 8)) + 'px';
        } else panel.style.top = '';
        b.setAttribute('aria-expanded', 'true');
        shown = g;
        var first = panel.querySelector('a.on') || panel.querySelector('a');
        if (first) first.focus({ preventScroll: true });
      });
      panel.addEventListener('click', function (e) { e.stopPropagation(); });
      panel.querySelector('.pclose').addEventListener('click', function () { close(true); });
    });
    document.addEventListener('click', function () { close(false); });
    window.addEventListener('scroll', scrolled, { passive: true });
    nav.addEventListener('scroll', function () { scrolled(); tip.hidden = true; }, { passive: true });
    window.addEventListener('resize', function () { close(false); });
    document.addEventListener('keydown', function (e) { if (e.key === 'Escape' && shown) close(true); });

    // Find a report: by its name, by what it answers, or by its section ("licensing", "finance"). Enter opens the first
    // that matches; the arrow keys walk the matches; "/" from anywhere on the page puts the cursor in the box.
    var find = document.getElementById('nav-find'), none = document.getElementById('nav-none'), count = document.getElementById('nav-count');
    if (find) {
      var links = Array.prototype.slice.call(nav.querySelectorAll('.glinks a'));
      function matches() { return links.filter(function (x) { return !x.hidden && x.offsetParent !== null; }); }
      function apply() {
        var q = find.value.trim().toLowerCase();
        close(false);
        nav.classList.toggle('finding', q !== '');
        // A report matches by its name or by what it answers; a section's own name brings all its reports; and when
        // nothing matches at all, a section's audience does ("finops" for Licensing), so the box is forgiving but exact first.
        // Several words match in any order ("shared not"). A view inside a page (data-view) is listed only when its own
        // name (data-name) or description matches: neither a section's name nor its page's brings every view with it.
        var words = q.split(/\s+/).filter(function (w) { return w !== ''; });
        function has(text) {
          text = text.toLowerCase();
          return words.every(function (w) { return text.indexOf(w) >= 0; });
        }
        function pass(audience) {
          var n = 0;
          grps.forEach(function (g) {
            var mine = g.classList.contains('mine');
            var words = (g.getAttribute('data-grp') || '') + (audience ? ' ' + (g.getAttribute('data-who') || '') : '');
            var whole = q !== '' && !mine && words.toLowerCase().indexOf(q) >= 0;
            var hit = 0;
            Array.prototype.forEach.call(g.querySelectorAll('.glinks a'), function (a) {
              var view = a.hasAttribute('data-view');
              var text = (view ? a.getAttribute('data-name') || '' : a.textContent) + ' ' + (a.getAttribute('data-what') || '');
              var m = view ? q !== '' && !mine && has(text) : q === '' || whole || has(text);
              a.hidden = !m;
              if (m) hit++;
            });
            g.hidden = q !== '' && (hit === 0 || mine);
            if (!mine) n += hit;
          });
          return n;
        }
        var n = pass(false);
        if (n === 0 && q !== '') n = pass(true);
        if (none) none.hidden = q === '' || n > 0;
        if (count) { count.hidden = q === '' || n === 0; count.textContent = n === 1 ? '1 match' : n + ' matches'; }
      }
      find.addEventListener('input', apply);
      find.addEventListener('keydown', function (e) {
        var m = matches();
        if (e.key === 'Enter') { if (m[0] && find.value.trim() !== '') location.href = m[0].href; }
        else if (e.key === 'Escape') { find.value = ''; apply(); }
        else if (e.key === 'ArrowDown' && m[0]) { e.preventDefault(); m[0].focus(); }
      });
      // Down and up move through the links showing, in the list or among the matches; up from the first goes back to the box.
      nav.addEventListener('keydown', function (e) {
        if ((e.key !== 'ArrowDown' && e.key !== 'ArrowUp') || e.target === find) return;
        var m = matches(), i = m.indexOf(document.activeElement);
        if (i < 0) return;
        e.preventDefault();
        if (e.key === 'ArrowDown') { if (m[i + 1]) m[i + 1].focus(); }
        else if (i === 0) find.focus(); else m[i - 1].focus();
      });
      document.addEventListener('keydown', function (e) {
        if (e.key !== '/' || e.ctrlKey || e.metaKey || e.altKey) return;
        var t = e.target, tag = t && t.tagName;
        if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT' || (t && t.isContentEditable)) return;
        e.preventDefault();
        find.focus();
        find.select();
      });
    }

    // What a report answers, beside its link: after a moment under the pointer, at once on keyboard focus.
    // To the right of the list, so it covers no other link; the pointer keeps its own shape.
    var wait = null;
    function what(el) {
      var text = el.getAttribute('data-what');
      if (!text || shown) return;
      tip.textContent = text;
      tip.hidden = false;
      var r = el.getBoundingClientRect(), n = nav.getBoundingClientRect(), t = tip.getBoundingClientRect();
      var x = n.right + 8, y = r.top;
      if (x + t.width > window.innerWidth - 8) { x = Math.max(8, r.left); y = r.bottom + 6; }   // a narrow window: under the link
      if (y + t.height > window.innerHeight - 8) y = Math.max(8, window.innerHeight - t.height - 8);
      tip.style.left = x + 'px';
      tip.style.top = y + 'px';
    }
    Array.prototype.forEach.call(nav.querySelectorAll('.glinks [data-what]'), function (el) {
      el.addEventListener('mouseenter', function () { clearTimeout(wait); wait = setTimeout(function () { what(el); }, 450); });
      el.addEventListener('mouseleave', function () { clearTimeout(wait); tip.hidden = true; });
      el.addEventListener('focus', function () { clearTimeout(wait); what(el); });
      el.addEventListener('blur', function () { clearTimeout(wait); tip.hidden = true; });
    });
  })();

  // The admin forms put the question on the button.
  /* A box that ticks or clears every box of one form (Admin › Access: the people and groups on the page). */
  document.querySelectorAll('input[data-check-all]').forEach(function (all) {
    all.addEventListener('change', function () {
      document.querySelectorAll('input[type="checkbox"][form="' + all.getAttribute('data-check-all') + '"]').forEach(function (b) { b.checked = all.checked; });
    });
  });
  document.querySelectorAll('button[data-confirm]').forEach(function (b) {
    b.addEventListener('click', function (e) { if (!window.confirm(b.getAttribute('data-confirm'))) e.preventDefault(); });
  });

  /* "Change it" beside an assumption opens its page at the field: ?focus=Name, or ?focus=name|key for a field of a
     row (a price), whose form holds the key in a hidden field. The field is scrolled to, focused and marked a moment. */
  (function () {
    var want = new URLSearchParams(window.location.search).get('focus');
    if (!want) return;
    var parts = want.split('|'), name = parts[0], key = parts.length > 1 ? parts.slice(1).join('|') : null, field = null;
    var esc = window.CSS && CSS.escape ? CSS.escape : function (s) { return s.replace(/["\\]/g, '\\$&'); };
    if (key !== null) {
      var hidden = Array.prototype.find.call(document.querySelectorAll('form input[type="hidden"]'), function (h) { return h.value === key; });
      if (hidden) field = hidden.form.querySelector('[name="' + esc(name) + '"]');
    } else field = document.querySelector('form [name="' + esc(name) + '"]:not([type="hidden"])');
    if (!field) return;
    var mark = field.closest('label') || field;
    mark.classList.add('focus-mark');
    field.scrollIntoView({ block: 'center' });
    field.focus({ preventScroll: true });
    setTimeout(function () { mark.classList.remove('focus-mark'); }, 4000);
  })();

  /* The place kept when this page was left for itself (see "Staying where you were", above) is put back, once: last
     in this file, when the tables that page in the browser have their first page and the page has its full height. */
  (function () {
    if (!store) return;
    var was = null;
    try { was = JSON.parse(store.getItem(PLACE) || 'null'); store.removeItem(PLACE); } catch (e) { was = null; }
    if (!was || typeof was.y !== 'number' || !samePath(String(was.p || ''), location.pathname)) return;
    if (Date.now() - was.t > 10 * 60 * 1000) return;   // a change that took longer than this was not being watched
    var entry = window.performance && performance.getEntriesByType ? performance.getEntriesByType('navigation')[0] : null;
    if (entry && entry.type !== 'navigate') return;   // Back, Forward, Reload: the browser's own
    if (new URLSearchParams(location.search).get('focus')) return;
    if (location.hash && (!was.a || location.hash !== '#' + was.a)) return;
    function put() {
      var side = document.querySelector('nav.side');
      if (side && was.n) side.scrollTop = was.n;
      window.scrollTo(was.x || 0, was.y);
    }
    put();
    // The browser goes to a #fragment in its own time, as late as the page's load: the place is put back after it too,
    // unless the person has scrolled meanwhile.
    if (location.hash) {
      var moved = false, stop = function () { moved = true; };
      window.addEventListener('wheel', stop, { passive: true, once: true });
      window.addEventListener('touchmove', stop, { passive: true, once: true });
      window.addEventListener('keydown', stop, { once: true });
      window.addEventListener('load', function () { if (!moved) { put(); setTimeout(function () { if (!moved) put(); }, 0); } });
    }
  })();
  // ---- Terms on this page ----------------------------------------------------------------------
  // The page's glossary terms (its information icons with data-term) and its metrics (figures with data-metric), and no
  // others, so a reader is never handed the whole glossary; typing finds any other term, metric or data source. A
  // term's icon shows its meaning on hover or focus; selecting it, or a figure's "How it's calculated", opens the entry
  // here, with its longer explanation, its examples and, for a metric, its calculation and the data it comes from.
  (function () {
    var panel = document.getElementById('terms');
    if (!panel) return;
    var list = document.getElementById('terms-list'), box = document.getElementById('terms-q'), csv = document.getElementById('terms-csv');
    var data = null, terms = {}, metrics = {}, sources = {}, opener = null;
    function keysOf(attr) {
      var out = [];
      document.querySelectorAll('main [' + attr + ']').forEach(function (b) {
        var k = b.getAttribute(attr);
        if (out.indexOf(k) < 0) out.push(k);
      });
      return out;
    }
    var termKeys = keysOf('data-term'), metricKeys = keysOf('data-metric');
    if (csv) csv.href = csv.getAttribute('href').split('&')[0] + '&keys=' + encodeURIComponent(termKeys.join(',')) +
      '&metrics=' + encodeURIComponent(metricKeys.join(','));
    var head = document.querySelector('.page-head .ph-title') || document.querySelector('.page-head') || document.querySelector('main h1');
    // Not on the Glossary page itself: it shows every entry already, and its own icons are no report's terms.
    var glossary = panel.getAttribute('data-glossary') || '';
    var onGlossary = glossary.length > 0 && (location.pathname === glossary || location.pathname.indexOf(glossary + '/') === 0);
    if ((termKeys.length || metricKeys.length) && head && !onGlossary) {
      var open = document.createElement('button');
      open.type = 'button';
      open.className = 'terms-open';
      open.textContent = 'Terms on this page';
      open.setAttribute('aria-controls', 'terms');
      open.addEventListener('click', function () { show(null, open); });
      head.appendChild(open);
    }

    function load(done) {
      if (data) { done(); return; }
      list.textContent = 'Reading the glossary...';
      fetch(panel.getAttribute('data-src'), { credentials: 'same-origin', headers: { 'Accept': 'application/json' } })
        .then(function (r) { if (!r.ok) throw new Error(); return r.json(); })
        .then(function (d) {
          data = d;
          (d.terms || []).forEach(function (t) { terms[t.key] = t; });
          (d.metrics || []).forEach(function (m) { metrics[m.key] = m; });
          (d.sources || []).forEach(function (x) { sources[x.key] = x; });
          // The reader's own votes, so each entry shows the one they picked. The entries show without them if they cannot be read.
          return fetch(panel.getAttribute('data-src') + '?mine=1', { credentials: 'same-origin', headers: { 'Accept': 'application/json' } })
            .then(function (r) { return r.ok ? r.json() : null; })
            .catch(function () { return null; });
        })
        .then(function (m) {
          votes = (m && m.ratings) || {};
          owners = {};
          ((m && m.owners) || []).forEach(function (o) { owners[o.scope + ':' + String(o.key).toUpperCase()] = o; });
          done();
        })
        .catch(function () { list.textContent = 'The glossary could not be read. The information icons still show each term.'; });
    }
    // ---- What the reader tells the glossary's owner -------------------------------------------------------------
    // Under each term: "Was this clear?" (one vote a person a term; the same vote again takes it back), and a question
    // or suggestion. Both are sent with the page's form token to data-post (GlossaryTermsModel), which answers in words
    // to show as they are. After Not useful or Vague the form opens, started at the kind that fits.
    var post = panel.getAttribute('data-post') || panel.getAttribute('data-src');
    var tokenBox = panel.querySelector('input[name="__RequestVerificationToken"]');
    var votes = {};
    // The directory's owners as set, by scope and key ("Entry:M-210", "Section:LICENSES", "Directory:*").
    var owners = {};
    // An entry's owner: its own, else its section's, else the whole directory's; the line says where it was set.
    function ownerLine(d, t) {
      var o = owners['Entry:' + String(t.ref || '').toUpperCase()], from = 'set for this entry';
      if (!o && t.section) {
        o = owners['Section:' + String(t.section).toUpperCase()];
        var sec = ((data && data.sections) || []).filter(function (x) { return x.key === t.section; })[0];
        from = 'set for the ' + (sec ? sec.name : 'its') + ' section';
      }
      if (!o) { o = owners['Directory:*']; from = 'set for the whole directory'; }
      if (!o) return;
      var p = el('p', 'tline gowner');
      p.appendChild(el('span', 'texl', 'Owner: '));
      p.appendChild(document.createTextNode(o.owner + (o.contact ? ' \u00b7 ' + o.contact : '') + ' '));
      p.appendChild(el('span', 'muted', '(' + from + ')'));
      d.appendChild(p);
    }
    var RATINGS = [['Useful', 'Useful'], ['NotUseful', 'Not useful'], ['Vague', 'Vague']];
    var KINDS = [['Question', 'A question'], ['Definition', 'A better definition'], ['Explanation', 'More explanation'], ['Example', 'An example']];
    var NOT_SENT = 'It was not sent. Try again in a minute.';
    function send(handler, fields) {
      var token = tokenBox ? tokenBox.value : '';
      var body = new URLSearchParams();
      Object.keys(fields).forEach(function (k) { body.append(k, fields[k]); });
      body.append('__RequestVerificationToken', token);
      return fetch(post + (post.indexOf('?') < 0 ? '?' : '&') + 'handler=' + handler, {
        method: 'POST', credentials: 'same-origin', body: body,
        headers: { 'Accept': 'application/json', 'RequestVerificationToken': token }
      }).then(function (r) { return r.json().catch(function () { return { ok: false, message: NOT_SENT }; }); })
        .catch(function () { return { ok: false, message: NOT_SENT }; });
    }
    function icon(label, text) {
      var b = el('button', 'infob', 'i');
      b.type = 'button';
      b.setAttribute('data-tip', text);
      b.setAttribute('aria-label', label + ': ' + text);
      b.addEventListener('focus', function () { showAt(b); });
      b.addEventListener('blur', function () { tip.hidden = true; });
      b.addEventListener('click', function (e) { e.preventDefault(); if (tip.hidden) showAt(b); else tip.hidden = true; });
      return b;
    }
    // subject: Term, Metric or Source (a data source); the same under each kind of entry.
    function feedback(t, subject) {
      subject = subject || 'Term';
      var id = subject + ':' + t.key;
      var box = el('div', 'tfb');
      var row = el('div', 'tfb-rate');
      row.appendChild(el('span', 'tfb-q', 'Was this clear?'));
      var said = el('p', 'tfb-said');
      said.setAttribute('role', 'status');
      var buttons = [];
      var ask = el('button', 'linkish tfb-ask', 'Ask a question or suggest a change');
      ask.type = 'button';
      var form = el('form', 'tfb-form');
      form.hidden = true;
      form.noValidate = true;
      var kindLabel = el('label', null, 'What is it ');
      kindLabel.appendChild(icon('What is it', 'What you are sending: a question about the term, a definition you find clearer, a request for more explanation, or an example from your own work.'));
      var kind = el('select');
      kind.name = 'kind';
      KINDS.forEach(function (k) { var o = el('option', null, k[1]); o.value = k[0]; kind.appendChild(o); });
      kindLabel.appendChild(kind);
      var textLabel = el('label', null, 'Your words ');
      textLabel.appendChild(icon('Your words', 'In your own words, 3 to 2,000 characters. The glossary\'s owner reads it and answers on the Glossary page, under Your questions and suggestions.'));
      var area = el('textarea');
      area.name = 'text';
      area.rows = 4;
      area.maxLength = 2000;
      textLabel.appendChild(area);
      var note = el('p', 'tfb-note');
      note.setAttribute('role', 'alert');
      var go = el('button', 'btn', 'Send');
      go.type = 'submit';
      var cancel = el('button', 'linkish', 'Cancel');
      cancel.type = 'button';
      var acts = el('div', 'tfb-acts');
      acts.appendChild(go);
      acts.appendChild(cancel);
      form.appendChild(kindLabel);
      form.appendChild(textLabel);
      form.appendChild(note);
      form.appendChild(acts);
      function openForm(k) {
        if (k) kind.value = k;
        form.hidden = false;
        ask.hidden = true;
        note.textContent = '';
        area.focus();
      }
      function closeForm() { form.hidden = true; ask.hidden = false; ask.focus(); }
      RATINGS.forEach(function (r) {
        var b = el('button', 'tfb-r', r[1]);
        b.type = 'button';
        b.setAttribute('data-r', r[0]);
        b.setAttribute('aria-pressed', votes[id] === r[0] ? 'true' : 'false');
        b.addEventListener('click', function () {
          buttons.forEach(function (x) { x.disabled = true; });
          send('rate', { subject: subject, key: t.key, rating: r[0], page: location.pathname }).then(function (d) {
            buttons.forEach(function (x) { x.disabled = false; });
            said.textContent = d.message || NOT_SENT;
            if (!d.ok) return;
            if (d.rating) votes[id] = d.rating; else delete votes[id];
            buttons.forEach(function (x) { x.setAttribute('aria-pressed', x.getAttribute('data-r') === d.rating ? 'true' : 'false'); });
            if (d.ask) openForm(d.ask);
          });
        });
        buttons.push(b);
        row.appendChild(b);
      });
      ask.addEventListener('click', function () { openForm(null); });
      cancel.addEventListener('click', closeForm);
      form.addEventListener('submit', function (e) {
        e.preventDefault();
        var text = area.value.trim();
        if (text.length < 3) { note.textContent = 'Write at least 3 characters.'; area.focus(); return; }
        go.disabled = true;
        send('ask', { subject: subject, key: t.key, kind: kind.value, text: text, page: location.pathname }).then(function (d) {
          go.disabled = false;
          if (!d.ok) { note.textContent = d.message || NOT_SENT; return; }
          area.value = '';
          form.hidden = true;
          ask.hidden = false;
          said.textContent = d.message;
        });
      });
      box.appendChild(row);
      box.appendChild(said);
      box.appendChild(ask);
      box.appendChild(form);
      return box;
    }
    function el(tag, cls, text) {
      var e = document.createElement(tag);
      if (cls) e.className = cls;
      if (text != null) e.textContent = text;
      return e;
    }
    function line(d, label, text) {
      if (!text) return;
      var p = el('p', 'tline');
      p.appendChild(el('span', 'texl', label + ' '));
      p.appendChild(document.createTextNode(text));
      d.appendChild(p);
    }
    function links(d, label, items, kind) {
      if (!items || !items.length) return;
      var n = el('p', 'tnot', label + ' ');
      items.forEach(function (o, i) {
        if (i) n.appendChild(document.createTextNode(', '));
        var b = el('button', 'linkish', o.name);
        b.type = 'button';
        b.addEventListener('click', function () { show({ kind: kind, key: o.key }); });
        n.appendChild(b);
      });
      n.appendChild(document.createTextNode('.'));
      d.appendChild(n);
    }
    // An entry's history: the release that first published it, then each change a release made (newest first),
    // folded when there is more than one. Who approved a change is on the Glossary page.
    function history(d, t) {
      var h = el('div', 'thist');
      h.appendChild(el('p', null, 'First published in ' + (t.since || '4.0.0') + '.'));
      var changes = t.changes || [];
      var host = h;
      if (changes.length > 1) {
        host = el('details');
        host.appendChild(el('summary', null, changes.length + ' changes since'));
        h.appendChild(host);
      }
      changes.forEach(function (c) {
        var was = String(c.was || '').replace(/\n/g, ' / ').trim();
        host.appendChild(el('p', null, 'Changed in ' + c.release + ': ' + c.what + ' was "' + was + (/[.!?]$/.test(was) ? '"' : '."') +
          (c.why ? ' Why: ' + c.why.replace(/\.\s*$/, '') + '.' : '')));
      });
      d.appendChild(h);
    }
    // A number typed in the search: T-012, M210, "m 210", "metric 210", D-03; a bare number names every kind.
    var REF = /^\s*(t|terms?|m|metrics?|d|data\s*sources?|sources?)?\s*[-#:.]?\s*(\d{1,4})\s*$/i;
    function refNumber(r) { return r ? parseInt(r.slice(r.indexOf('-') + 1), 10) : 0; }
    function byRef(q) {
      var m = REF.exec(q);
      if (!m) return null;
      var n = parseInt(m[2], 10), k = (m[1] || '').toLowerCase();
      if (!n) return null;
      var want = !k ? null : k.charAt(0) === 't' ? 'term' : k.charAt(0) === 'm' ? 'metric' : 'source';
      var out = [];
      [['term', terms], ['metric', metrics], ['source', sources]].forEach(function (p) {
        if (want && want !== p[0]) return;
        Object.keys(p[1]).forEach(function (key) { if (refNumber(p[1][key].ref) === n) out.push({ kind: p[0], entry: p[1][key] }); });
      });
      return out;
    }
    function item(kind, t, openIt) {
      var d = el('details', 'term ' + kind);
      d.id = 'g' + kind[0] + '-' + t.key;
      if (openIt) d.open = true;
      var s = el('summary');
      var name = el('b');
      if (t.ref) { name.appendChild(el('span', 'gref', t.ref)); name.appendChild(document.createTextNode(' ')); }
      name.appendChild(document.createTextNode(t.name));
      s.appendChild(name);
      if (t.proposed) s.appendChild(el('span', 'proposed', 'Proposed'));
      s.appendChild(el('span', 'tshort', t.short));
      d.appendChild(s);
      if (kind === 'term') {
        if (t.more) d.appendChild(el('p', null, t.more));
      } else if (kind === 'metric') {
        line(d, "How it's calculated:", t.calculation);
        line(d, 'Who is counted:', t.counted);
        line(d, 'Days:', t.days);
        line(d, 'Changed by:', t.setting);
        line(d, 'Target:', t.target);
      } else {
        line(d, 'How it is captured:', t.captured);
        line(d, 'Comes from:', t.from);
        line(d, 'How fresh:', t.refresh);
        line(d, 'Goes back:', t.history);
        line(d, 'One record is:', t.detail);
        line(d, 'Kept:', t.kept);
        line(d, 'What it cannot tell:', t.limits);
      }
      (t.examples || []).forEach(function (x) { line(d, 'Example:', x); });
      if (kind === 'term') links(d, 'Not the same as', t.notSameAs, 'term');
      if (kind === 'metric') {
        links(d, 'Terms:', t.terms, 'term');
        links(d, 'Data from:', t.sources, 'source');
      }
      if (t.proposed) d.appendChild(el('p', 'tnote', 'Proposed: this is today\'s rule, waiting for the business owner\'s decision.'));
      ownerLine(d, t);
      history(d, t);
      d.appendChild(feedback(t, kind === 'term' ? 'Term' : kind === 'metric' ? 'Metric' : 'Source'));
      return d;
    }
    function has(q, t) {
      return t.name.toLowerCase().indexOf(q) >= 0 || (t.short || '').toLowerCase().indexOf(q) >= 0 || (t.ref || '').toLowerCase() === q ||
        (t.alsoCalled || []).some(function (a) { return a.toLowerCase().indexOf(q) >= 0; });
    }
    function group(title, kind, entries, focus) {
      if (!entries.length) return;
      list.appendChild(el('h3', 'tother', title));
      entries.forEach(function (t) { list.appendChild(item(kind, t, focus && focus.kind === kind && focus.key === t.key)); });
    }
    // A term only a figure's card carries, beside that figure's metric of the same name or one that names the term,
    // is the metric's: it is listed once, as the metric, whose entry links the term. A term the page uses anywhere
    // else stays in the list.
    function folded(key) {
      var nodes = document.querySelectorAll('main [data-term]');
      var seen = false;
      for (var i = 0; i < nodes.length; i++) {
        if (nodes[i].getAttribute('data-term') !== key) continue;
        seen = true;
        var card = nodes[i].closest('.kpi');
        var calc = card && card.querySelector('[data-metric]');
        var m = calc && metrics[calc.getAttribute('data-metric')];
        if (!m) return false;
        var same = m.name.toLowerCase() === (terms[key] ? terms[key].name.toLowerCase() : '');
        var names = (m.terms || []).some(function (x) { return x.key === key; });
        if (!same && !names) return false;
      }
      return seen;
    }
    function render(focus) {
      list.textContent = '';
      var q = (box.value || '').trim().toLowerCase();
      var hits = q.length ? byRef(q) : null;
      if (hits) {
        list.appendChild(el('h3', 'tother', 'Found by its number'));
        hits.forEach(function (h) { list.appendChild(item(h.kind, h.entry, true)); });
        if (!hits.length) list.appendChild(el('p', 'tnone', 'No term, metric or data source has that number.'));
        return;
      }
      var pm = metricKeys.filter(function (k) { return metrics[k]; }).map(function (k) { return metrics[k]; });
      var pt = termKeys.filter(function (k) { return terms[k] && !folded(k); }).map(function (k) { return terms[k]; });
      var shown = {};
      pm.forEach(function (t) { shown['metric:' + t.key] = 1; });
      pt.forEach(function (t) { shown['term:' + t.key] = 1; });
      var extra = [];
      if (focus) {
        var f = focus.kind === 'term' ? terms[focus.key] : focus.kind === 'metric' ? metrics[focus.key] : sources[focus.key];
        if (f && !(focus.kind !== 'source' && shown[focus.kind + ':' + f.key])) extra.push(f);
      }
      if (q.length) { pm = pm.filter(function (t) { return has(q, t); }); pt = pt.filter(function (t) { return has(q, t); }); }
      if (extra.length) group(focus.kind === 'source' ? 'Data source' : focus.kind === 'metric' ? 'Metric' : 'Term', focus.kind, extra, focus);
      group('Metrics on this page', 'metric', pm, focus);
      group('Terms on this page', 'term', pt, focus);
      if (q.length >= 2) {
        var other = function (all, kind) {
          return Object.keys(all).map(function (k) { return all[k]; })
            .filter(function (t) { return !shown[kind + ':' + t.key] && has(q, t); }).slice(0, 6);
        };
        group('Other terms', 'term', other(terms, 'term'), null);
        group('Other metrics', 'metric', other(metrics, 'metric'), null);
        group('Data sources', 'source', other(sources, 'source'), null);
      }
      if (!list.firstChild) list.appendChild(el('p', 'tnone', 'Nothing in the glossary has that word.'));
      if (focus) {
        var at = document.getElementById('g' + focus.kind[0] + '-' + focus.key);
        if (at) at.scrollIntoView({ block: 'nearest' });
      }
    }
    function show(focus, from) {
      if (from !== undefined || panel.hidden) opener = from || document.activeElement;
      tip.hidden = true;
      panel.hidden = false;
      document.documentElement.classList.add('terms-on');
      load(function () { render(focus); });
      if (!focus) box.focus();
      else { var x = panel.querySelector('.terms-x'); if (x) x.focus(); }
    }
    function hide() {
      panel.hidden = true;
      document.documentElement.classList.remove('terms-on');
      if (opener && opener.focus) opener.focus();
    }
    panel.querySelector('.terms-x').addEventListener('click', hide);
    panel.addEventListener('keydown', function (e) { if (e.key === 'Escape') hide(); });
    box.addEventListener('input', function () { if (data) render(null); });
    // A term's icon opens the term (its hover and focus still show the meaning); a figure's button opens its metric.
    document.querySelectorAll('button.infob[data-term]').forEach(function (b) {
      b.addEventListener('click', function (e) { e.stopImmediatePropagation(); show({ kind: 'term', key: b.getAttribute('data-term') }, b); }, true);
    });
    document.querySelectorAll('button.kcalc[data-metric]').forEach(function (b) {
      b.addEventListener('click', function () { show({ kind: 'metric', key: b.getAttribute('data-metric') }, b); });
    });
    if (location.hash === '#terms' && (termKeys.length || metricKeys.length)) show(null);
  })();
})();
