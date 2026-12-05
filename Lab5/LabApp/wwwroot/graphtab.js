'use strict';
/* ============================================================
   Лабораторная работа №5 · Вкладка «Задание 1»: редактор графа.
   Вычисления (матрицы, проверки ввода, обходы, сохранение файлов)
   выполняются на сервере через API; здесь — отрисовка канваса,
   таблиц матриц и воспроизведение шагов обхода.
   ============================================================ */

const GraphTab = (() => {

  const S = {
    graph: null,          // состояние графа с сервера: {directed, nodes, edges, seqNode, seqEdge}
    adj: null,            // матрица смежности (DTO с сервера)
    inc: null,            // матрица инцидентности (DTO с сервера)
    sel: null,            // {type:'node'|'edge', id} | null
    mode: 'select',       // select | addNode | addEdge
    pendingFrom: null,    // вершина-исток в режиме «+ Ребро»
    mouse: { x: 500, y: 300 },
    algo: 'bfs',
    session: null,        // {steps, idx, playing, timer}
    delay: 400,
    drag: null,           // активное перетаскивание вершины
    presetChoice: '',     // выбранный пресет в списке
    presets: []           // список пресетов с сервера
  };

  const STORE_KEY = 'lab5.graph.v2';

  function byId(id) { return document.getElementById(id); }
  function SVG_NS() { return 'http://www.w3.org/2000/svg'; }
  function svgEl(tag, attrs) {
    const e = document.createElementNS(SVG_NS(), tag);
    for (const k in attrs) e.setAttribute(k, attrs[k]);
    return e;
  }

  /* ---------- Поиск в текущем состоянии графа ---------- */

  function nodeById(id) { return S.graph.nodes.find(n => n.id === id) || null; }
  function edgeById(id) { return S.graph.edges.find(e => e.id === id) || null; }
  function nodeIndex(id) { return S.graph.nodes.findIndex(n => n.id === id); }

  function nodeRadiusOf(n) {
    const len = String(n.name).length;
    return len <= 2 ? 22 : (len <= 4 ? 26 : 30);
  }
  function clampXY(x, y) {
    return [Math.max(45, Math.min(955, x)), Math.max(45, Math.min(575, y))];
  }

  /* ---------- Операции редактирования: сервер выполняет, клиент рисует ---------- */

  let editChain = Promise.resolve();
  function editReq(payload) {
    // Последовательное выполнение: каждая операция получает актуальное состояние графа.
    const run = editChain.then(() => App.api('/api/graph/edit', payload));
    editChain = run.then(() => undefined, () => undefined);
    return run;
  }

  function applyView(view, opts) {
    opts = opts || {};
    S.graph = view.graph;
    S.adj = view.adj;
    S.inc = view.inc;
    if (S.sel) {
      // выбранная вершина/ребро могли исчезнуть (например, при смене типа графа)
      const ok = S.sel.type === 'node' ? nodeById(S.sel.id) : edgeById(S.sel.id);
      if (!ok) S.sel = null;
    }
    resetSession();
    saveState();
    renderAll();
    const ta = byId('matrixInput');
    if (!opts.keepMatrixInput && document.activeElement !== ta) ta.value = view.matrixText;
    if (!opts.silent) {
      let msg = view.message || '';
      if (view.warnings && view.warnings.length) msg += (msg ? ' ' : '') + view.warnings.join(' ');
      if (msg) App.toast(msg);
    }
    updateSelBar();
  }

  function resetSession() {
    if (S.session && S.session.timer) clearTimeout(S.session.timer);
    S.session = null;
  }

  /* ---------- Черновик в браузере ---------- */

  function saveState() {
    try { localStorage.setItem(STORE_KEY, JSON.stringify(S.graph)); } catch (e) { /* приватный режим — просто пропускаем */ }
  }
  function restoreState() {
    try {
      const raw = localStorage.getItem(STORE_KEY);
      if (!raw) return null;
      const g = JSON.parse(raw);
      return g && Array.isArray(g.nodes) && Array.isArray(g.edges) ? g : null;
    } catch (e) { return null; }
  }

  /* ---------- Геометрия ---------- */

  function edgeGeometry(e) {
    const a = nodeById(e.from), b = nodeById(e.to);
    if (!a || !b) return null;
    const ra = nodeRadiusOf(a), rb = nodeRadiusOf(b);
    const dx = b.x - a.x, dy = b.y - a.y;
    const dist = Math.hypot(dx, dy) || 1;
    const ux = dx / dist, uy = dy / dist;
    const p1 = { x: a.x + ux * (ra + 3), y: a.y + uy * (ra + 3) };
    const p2 = { x: b.x - ux * (rb + 8), y: b.y - uy * (rb + 8) };
    const anti = S.graph.directed && S.graph.edges.some(x => x.from === e.to && x.to === e.from);
    let d, mid;
    if (anti) {
      const mx = (a.x + b.x) / 2, my = (a.y + b.y) / 2;
      const c = { x: mx - uy * 26, y: my + ux * 26 };
      d = 'M ' + p1.x + ' ' + p1.y + ' Q ' + c.x + ' ' + c.y + ' ' + p2.x + ' ' + p2.y;
      mid = { x: 0.25 * p1.x + 0.5 * c.x + 0.25 * p2.x, y: 0.25 * p1.y + 0.5 * c.y + 0.25 * p2.y };
    } else {
      d = 'M ' + p1.x + ' ' + p1.y + ' L ' + p2.x + ' ' + p2.y;
      mid = { x: (p1.x + p2.x) / 2, y: (p1.y + p2.y) / 2 };
    }
    return { d, mid, anti };
  }

  function svgPoint(evt) {
    const svg = byId('canvas');
    const pt = svg.createSVGPoint();
    pt.x = evt.clientX; pt.y = evt.clientY;
    const m = svg.getScreenCTM();
    if (!m) return { x: 0, y: 0 };
    const p = pt.matrixTransform(m.inverse());
    return { x: p.x, y: p.y };
  }

  /* ---------- Отрисовка канваса ---------- */

  function currentStep() {
    return S.session && S.session.steps[S.session.idx] ? S.session.steps[S.session.idx] : null;
  }

  function renderCanvas() {
    const g = S.graph;
    const gE = byId('gEdges'), gN = byId('gNodes'), gP = byId('gPreview');
    gE.innerHTML = ''; gN.innerHTML = ''; gP.innerHTML = '';
    byId('emptyHint').setAttribute('visibility', g.nodes.length ? 'hidden' : 'visible');

    const step = currentStep();
    const visitedSet = new Set(step ? step.visited : []);
    const agendaSet = new Set(step ? step.agenda : []);
    const orderMap = new Map((step ? step.order : []).map((id, i) => [id, i + 1]));
    const treeSet = new Set(step ? step.treeEdges : []);

    // Рёбра
    for (const e of g.edges) {
      const geo = edgeGeometry(e);
      if (!geo) continue;
      const isTree = treeSet.has(e.id);
      const isActive = !!(step && step.activeEdgeId === e.id);
      const cls = ['svgEdge'];
      if (isTree) cls.push('tree');
      if (isActive) cls.push(step.edgeKind === 'skip' ? 'rejected' : 'active');
      const grp = svgEl('g', { class: cls.join(' ') });

      const line = svgEl('path', { class: 'line', d: geo.d });
      if (g.directed) {
        line.setAttribute('marker-end', 'url(#arrow-' + (isActive && step.edgeKind === 'skip' ? 'red' : (isTree || isActive ? 'teal' : 'gray')) + ')');
      }
      grp.appendChild(line);

      const hit = svgEl('path', { class: 'hit', d: geo.d });
      hit.setAttribute('fill', 'none');
      hit.setAttribute('stroke', 'transparent');
      hit.setAttribute('stroke-width', '16');
      hit.style.pointerEvents = 'stroke';
      hit.style.cursor = 'pointer';
      hit.dataset.edgeId = e.id;
      hit.addEventListener('pointerdown', onEdgePointerDown);
      grp.appendChild(hit);

      // Вес ребра
      const lbl = svgEl('g', {
        class: 'svgEdgeLabel' + (isTree ? ' tree' : '') + (isActive ? ' ' + (step.edgeKind === 'skip' ? 'rejected' : 'active') : '')
      });
      const txt = String(e.w);
      const w = txt.length * 7 + 10;
      lbl.appendChild(svgEl('rect', {
        x: geo.mid.x - w / 2, y: geo.mid.y - 9, width: w, height: 18, rx: 6
      }));
      const t = svgEl('text', { x: geo.mid.x, y: geo.mid.y + 1 });
      t.textContent = txt;
      lbl.appendChild(t);
      grp.appendChild(lbl);
      gE.appendChild(grp);
    }

    // Предпросмотр нового ребра
    if (S.mode === 'addEdge' && S.pendingFrom !== null) {
      const a = nodeById(S.pendingFrom);
      if (a) {
        const ra = nodeRadiusOf(a);
        const dx = S.mouse.x - a.x, dy = S.mouse.y - a.y;
        const dist = Math.hypot(dx, dy) || 1;
        const p1 = { x: a.x + dx / dist * (ra + 3), y: a.y + dy / dist * (ra + 3) };
        const grp = svgEl('g', { class: 'svgPreview' });
        grp.appendChild(svgEl('path', { d: 'M ' + p1.x + ' ' + p1.y + ' L ' + S.mouse.x + ' ' + S.mouse.y }));
        gP.appendChild(grp);
      }
    }

    // Вершины
    for (const n of g.nodes) {
      const r = nodeRadiusOf(n);
      const cls = ['svgNode'];
      if (step && step.curId === n.id) cls.push('current');
      else if (agendaSet.has(n.id)) cls.push('frontier');
      else if (visitedSet.has(n.id)) cls.push('visited');
      if (S.sel && S.sel.type === 'node' && S.sel.id === n.id) cls.push('selected');

      const grp = svgEl('g', { class: cls.join(' ') });
      if (S.sel && S.sel.type === 'node' && S.sel.id === n.id) {
        grp.appendChild(svgEl('circle', { class: 'halo', cx: n.x, cy: n.y, r: r + 6 }));
      }
      const body = svgEl('circle', { class: 'body', cx: n.x, cy: n.y, r: r });
      body.dataset.nodeId = n.id;
      grp.appendChild(body);
      const t = svgEl('text', { class: 'lbl', x: n.x, y: n.y });
      t.textContent = n.name;
      grp.appendChild(t);

      const ord = orderMap.get(n.id);
      if (ord) {
        const bx = n.x + (r - 2) * 0.72, by = n.y - (r - 2) * 0.72;
        grp.appendChild(svgEl('circle', { class: 'badge', cx: bx, cy: by, r: 9 }));
        const bt = svgEl('text', { class: 'badgeTxt', x: bx, y: by + 0.5 });
        bt.textContent = ord;
        grp.appendChild(bt);
      }

      grp.style.cursor = S.mode === 'select' ? 'move' : 'pointer';
      body.addEventListener('pointerdown', ev => onNodePointerDown(ev, n.id));
      body.addEventListener('dblclick', () => onNodeDblClick(n.id));
      gN.appendChild(grp);
    }
  }

  /* ---------- Взаимодействие с канвасом ---------- */

  function onNodePointerDown(ev, id) {
    if (!S.graph) return;
    ev.stopPropagation();
    if (S.mode === 'addEdge') {
      if (S.pendingFrom === null) {
        S.pendingFrom = id;
        App.toast('Вершина-исток: ' + nodeById(id).name + ' — теперь щёлкни по вершине-приёмнику');
        renderCanvas();
        return;
      }
      if (S.pendingFrom === id) {
        S.pendingFrom = null;
        renderCanvas();
        return;
      }
      addEdgeBetween(S.pendingFrom, id);
      return;
    }
    if (S.mode === 'addNode') return; // щелчки по вершинам в этом режиме игнорируются
    // Режим «Выбор»: перетаскивание (координаты правит клиент, серверу они уезжают со следующей операцией)
    const n = nodeById(id);
    const p = svgPoint(ev);
    S.drag = { id, offX: p.x - n.x, offY: p.y - n.y, moved: false, sx: p.x, sy: p.y };
    try { byId('canvas').setPointerCapture(ev.pointerId); } catch (e) { /* синтетические события — захват не нужен */ }
  }

  async function addEdgeBetween(fromId, toId) {
    S.pendingFrom = null;
    try {
      const view = await editReq({ graph: S.graph, op: 'addEdge', fromId, toId });
      const newEdge = view.graph.edges[view.graph.edges.length - 1];
      S.sel = { type: 'edge', id: newEdge.id };
      applyView(view);
    } catch (err) {
      App.toast(err.message, true);
      renderCanvas();
    }
  }

  function onNodeDblClick(id) {
    if (S.mode !== 'select') return;
    S.sel = { type: 'node', id };
    updateSelBar();
    renderCanvas();
    byId('selName').focus();
    byId('selName').select();
  }

  function onEdgePointerDown(ev) {
    if (S.mode !== 'select') return;
    ev.stopPropagation();
    const id = Number(ev.target.dataset.edgeId);
    S.sel = { type: 'edge', id };
    updateSelBar();
    renderCanvas();
  }

  function onBackgroundPointerDown(ev) {
    if (!S.graph) return;
    if (S.mode === 'addNode') {
      addNodeAt(svgPoint(ev));
      return;
    }
    if (S.mode === 'addEdge') {
      if (S.pendingFrom !== null) { S.pendingFrom = null; renderCanvas(); }
      return;
    }
    if (S.sel) { S.sel = null; updateSelBar(); renderCanvas(); }
  }

  async function addNodeAt(p) {
    try {
      const view = await editReq({ graph: S.graph, op: 'addNode', x: p.x, y: p.y });
      const newNode = view.graph.nodes[view.graph.nodes.length - 1];
      S.sel = { type: 'node', id: newNode.id };
      applyView(view);
    } catch (err) { App.toast(err.message, true); }
  }

  function wireCanvas() {
    const svg = byId('canvas');
    svg.addEventListener('pointerdown', ev => {
      if (ev.target === svg || ev.target.tagName.toLowerCase() === 'rect' || ev.target.id === 'emptyHint') onBackgroundPointerDown(ev);
    });
    svg.addEventListener('pointermove', ev => {
      if (!S.graph) return;
      const p = svgPoint(ev);
      S.mouse = p;
      if (S.drag) {
        const n = nodeById(S.drag.id);
        if (!n) { S.drag = null; return; }
        const [cx, cy] = clampXY(p.x - S.drag.offX, p.y - S.drag.offY);
        if (Math.hypot(p.x - S.drag.sx, p.y - S.drag.sy) > 4) S.drag.moved = true;
        n.x = cx; n.y = cy;
        renderCanvas();
      } else if (S.mode === 'addEdge' && S.pendingFrom !== null) {
        renderCanvas();
      }
    });
    svg.addEventListener('pointerup', () => {
      if (S.drag) {
        const id = S.drag.id;
        S.drag = null;
        S.sel = { type: 'node', id };
        updateSelBar();
        renderCanvas();
        saveState();
      }
    });
    svg.addEventListener('pointerleave', () => { if (S.drag) { S.drag = null; renderCanvas(); } });
    svg.addEventListener('dblclick', ev => {
      if (!S.graph) return;
      if (ev.target === svg || ev.target.tagName.toLowerCase() === 'rect' || ev.target.id === 'emptyHint') {
        if (S.mode === 'select') addNodeAt(svgPoint(ev));
      }
    });
  }

  document.addEventListener('keydown', ev => {
    const tag = (document.activeElement && document.activeElement.tagName) || '';
    if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT') return;
    if (ev.key === 'Escape') {
      if (S.pendingFrom !== null) { S.pendingFrom = null; renderCanvas(); App.toast('Создание ребра отменено'); }
      else if (S.sel) { S.sel = null; updateSelBar(); renderCanvas(); }
    } else if (ev.key === 'Delete' || ev.key === 'Backspace') {
      if (S.sel) { ev.preventDefault(); deleteSelected('only'); }
    }
  });

  /* ---------- Режимы инструментов ---------- */

  function setMode(mode) {
    S.mode = mode;
    S.pendingFrom = null;
    document.querySelectorAll('#modeSwitch .seg').forEach(b => b.classList.toggle('active', b.dataset.mode === mode));
    const hints = {
      select: 'Перетаскивай вершины мышью, <b>двойной щелчок</b> по полю — новая вершина',
      addNode: 'Щёлкни по свободному месту — там появится вершина',
      addEdge: 'Щёлкни по вершине-истоку, затем по вершине-приёмнику (<b>Esc</b> — отмена)'
    };
    byId('modeHint').innerHTML = hints[mode] || '';
    renderCanvas();
  }

  /* ---------- Панель свойств выбранного ---------- */

  let previewSeq = 0;

  async function updateCascadePreview() {
    const sel = S.sel;
    if (!sel) return;
    const seq = ++previewSeq;
    try {
      const res = await App.api('/api/graph/cascade-preview', {
        graph: S.graph, kind: sel.type, id: sel.id, rootId: currentStartId()
      });
      // Ответ мог устареть: выбор сменился, пока запрос летел.
      if (seq !== previewSeq || !S.sel || S.sel.id !== sel.id || S.sel.type !== sel.type) return;
      const doomed = res.names || [];
      byId('selCascadeBtn').textContent = doomed.length
        ? 'Удалить с потомками (' + doomed.length + ')'
        : 'Удалить с потомками';
      byId('selCascadeBtn').hidden = false;
      byId('selHint').textContent = sel.type === 'node'
        ? (doomed.length
          ? '«С потомками»: вместе с ' + nodeById(sel.id).name + ' исчезнут вершины, которые держатся только на ней: ' + doomed.join(', ') + '.'
          : '«С потомками»: потомков нет — удалится только сама вершина (с её рёбрами).')
        : (doomed.length
          ? '«С потомками»: после удаления ребра потеряют связь с остальным графом и исчезнут: ' + doomed.join(', ') + '.'
          : '«С потомками»: «висящей» части нет — удалится только само ребро.');
    } catch (e) { /* оценки нет — кнопка просто без счётчика */ }
  }

  function updateSelBar() {
    const bar = byId('selBar');
    if (!S.sel || !S.graph) { bar.hidden = true; return; }
    if (S.sel.type === 'node') {
      const n = nodeById(S.sel.id);
      if (!n) { S.sel = null; bar.hidden = true; return; }
      bar.hidden = false;
      byId('selTitle').textContent = 'Выбрана вершина ' + n.name;
      byId('selNameField').hidden = false;
      byId('selName').value = n.name;
      byId('selWeightField').hidden = true;
      byId('selFlipBtn').hidden = true;
      byId('selDeleteBtn').textContent = 'Удалить только вершину';
      byId('selCascadeBtn').textContent = 'Удалить с потомками';
      byId('selCascadeBtn').hidden = false;
      byId('selHint').textContent = 'Оцениваю «висящую» часть…';
    } else {
      const e = edgeById(S.sel.id);
      if (!e) { S.sel = null; bar.hidden = true; return; }
      const a = nodeById(e.from), b = nodeById(e.to);
      bar.hidden = false;
      byId('selTitle').textContent = 'Выбрано ребро ' + a.name + (S.graph.directed ? ' → ' : ' — ') + b.name + ' (вес ' + e.w + ')';
      byId('selNameField').hidden = true;
      byId('selWeightField').hidden = false;
      byId('selWeight').value = e.w;
      byId('selFlipBtn').hidden = !S.graph.directed;
      byId('selDeleteBtn').textContent = 'Удалить только ребро';
      byId('selCascadeBtn').textContent = 'Удалить с потомками';
      byId('selCascadeBtn').hidden = false;
      byId('selHint').textContent = 'Оцениваю «висящую» часть…';
    }
    updateCascadePreview();
  }

  async function deleteSelected(kind) {
    if (!S.sel) return;
    const sel = S.sel;
    const op = sel.type === 'node'
      ? (kind === 'cascade' ? 'deleteNodeCascade' : 'deleteNode')
      : (kind === 'cascade' ? 'deleteEdgeCascade' : 'deleteEdge');
    try {
      const view = await editReq({ graph: S.graph, op, id: sel.id, rootId: currentStartId() });
      S.sel = null;
      applyView(view);
    } catch (err) { App.toast(err.message, true); }
  }

  /* ---------- Матрицы (таблицы с сервера) ---------- */

  function renderMatrices() {
    const adjWrap = byId('adjTable'), incWrap = byId('incTable');
    adjWrap.innerHTML = ''; incWrap.innerHTML = '';

    if (!S.graph.nodes.length) {
      const empty = '<p class="mHint" style="padding:10px">Граф пуст — матрицы появятся, когда будут вершины.</p>';
      adjWrap.innerHTML = empty;
      incWrap.innerHTML = empty;
      byId('incHint').textContent = 'строка — вершина, столбец — ребро.';
      return;
    }

    const selIdx = S.sel && S.sel.type === 'node' ? nodeIndex(S.sel.id) : -1;

    // Смежность
    const m = S.adj;
    const t1 = document.createElement('table');
    t1.className = 'matrix';
    const th1 = t1.createTHead().insertRow();
    th1.appendChild(document.createElement('th')).textContent = '';
    m.cols.forEach((c, j) => {
      const th = document.createElement('th');
      th.textContent = c;
      if (j === selIdx) th.classList.add('hl');
      th1.appendChild(th);
    });
    const tb1 = t1.createTBody();
    m.rows.forEach((rn, i) => {
      const row = tb1.insertRow();
      const th = document.createElement('th');
      th.textContent = rn;
      if (i === selIdx) th.classList.add('hl');
      row.appendChild(th);
      m.data[i].forEach((v, j) => {
        const td = row.insertCell();
        td.textContent = v;
        if (v === 0) td.className = 'zero'; else td.className = 'wgt';
        if (i === selIdx || j === selIdx) td.classList.add('hl');
      });
    });
    adjWrap.appendChild(t1);

    // Инцидентность
    const im = S.inc;
    const incHint = byId('incHint');
    incHint.textContent = S.graph.directed
      ? 'строка — вершина, столбец — ребро; 1 — ребро выходит из вершины, −1 — входит в неё.'
      : 'строка — вершина, столбец — ребро; 1 — вершина — конец ребра.';
    if (!S.graph.edges.length) {
      incWrap.innerHTML = '<p class="mHint" style="padding:10px">В графе нет рёбер — столбцов не будет.</p>';
      return;
    }
    const t2 = document.createElement('table');
    t2.className = 'matrix';
    const th2 = t2.createTHead().insertRow();
    th2.appendChild(document.createElement('th')).textContent = '';
    im.cols.forEach(c => {
      const th = document.createElement('th');
      th.textContent = c;
      th.title = im.legend[Number(c.slice(1)) - 1] || '';
      th2.appendChild(th);
    });
    const tb2 = t2.createTBody();
    im.rows.forEach((rn, i) => {
      const row = tb2.insertRow();
      const th = document.createElement('th');
      th.textContent = rn;
      if (i === selIdx) th.classList.add('hl');
      row.appendChild(th);
      im.data[i].forEach(v => {
        const td = row.insertCell();
        td.textContent = v;
        if (v === 0) td.className = 'zero'; else td.className = 'wgt';
      });
    });
    incWrap.appendChild(t2);
    const leg = document.createElement('p');
    leg.className = 'mHint';
    leg.textContent = im.legend.join(' · ');
    incWrap.appendChild(leg);
  }

  /* ---------- Стартовая вершина и обходы ---------- */

  function currentStartId() {
    if (!S.graph || !S.graph.nodes.length) return null;
    const id = parseInt(byId('startSelect').value, 10);
    return nodeById(id) ? id : S.graph.nodes[0].id;
  }

  function updateStartSelect() {
    const sel = byId('startSelect');
    const prev = parseInt(sel.value, 10);
    sel.innerHTML = '';
    if (!S.graph.nodes.length) {
      const o = document.createElement('option');
      o.textContent = 'граф пуст';
      o.value = '';
      sel.appendChild(o);
      sel.disabled = true;
      return;
    }
    sel.disabled = false;
    S.graph.nodes.forEach(n => {
      const o = document.createElement('option');
      o.value = n.id;
      o.textContent = n.name;
      sel.appendChild(o);
    });
    if (nodeById(prev)) sel.value = prev;
    else sel.value = S.graph.nodes[0].id;
  }

  async function ensureSession() {
    if (S.session) return S.session;
    const startId = currentStartId();
    if (startId === null) { App.toast('Граф пуст — добавь вершины, затем запусти обход', true); return null; }
    try {
      const res = await App.api('/api/traversal', { graph: S.graph, algo: S.algo, startId });
      S.session = { steps: res.steps, idx: 0, playing: false, timer: null };
      renderSessionUI();
      renderCanvas();
      return S.session;
    } catch (err) { App.toast(err.message, true); return null; }
  }

  function setPlaying(on) {
    const s = S.session;
    if (!s) return;
    s.playing = on;
    if (s.timer) { clearTimeout(s.timer); s.timer = null; }
    byId('playBtn').textContent = on ? '⏸ Пауза' : (s.idx >= s.steps.length - 1 ? '▶ Запустить заново' : '▶ Продолжить');
    if (on) scheduleTick();
  }

  function scheduleTick() {
    const s = S.session;
    if (!s || !s.playing) return;
    s.timer = setTimeout(() => {
      if (!S.session || !S.session.playing) return;
      if (S.session.idx < S.session.steps.length - 1) {
        S.session.idx++;
        renderSessionUI();
        renderCanvas();
        scheduleTick();
      } else {
        setPlaying(false);
      }
    }, S.delay);
  }

  function renderSessionUI() {
    const s = S.session;
    const counter = byId('stepCounter');
    const bar = byId('progressBar');
    const desc = byId('descBox');
    const list = byId('stepList');
    const playBtn = byId('playBtn'), stepBtn = byId('stepBtn'), endBtn = byId('endBtn'), backBtn = byId('backBtn'), resetBtn = byId('resetBtn');
    byId('delayVal').textContent = S.delay;

    if (!s) {
      counter.textContent = 'шаг 0 / 0';
      bar.style.width = '0';
      desc.className = 'descBox muted';
      desc.textContent = 'Выбери алгоритм и стартовую вершину справа, затем нажми «Запустить обход» — покажу ' +
        'процесс по шагам: какая вершина обрабатывается, куда идём и что попадает в очередь или стек.';
      list.innerHTML = '<div class="stepEmpty">Шаги появятся после запуска обхода.</div>';
      playBtn.textContent = '▶ Запустить обход';
      playBtn.disabled = !S.graph || !S.graph.nodes.length;
      stepBtn.disabled = endBtn.disabled = true;
      backBtn.disabled = resetBtn.disabled = true;
      byId('legend').hidden = true;
      renderStateRows(null);
      return;
    }

    const last = s.steps.length - 1;
    const step = s.steps[s.idx];
    counter.textContent = 'шаг ' + (s.idx + 1) + ' / ' + s.steps.length;
    bar.style.width = (s.idx / last * 100).toFixed(1) + '%';
    desc.className = 'descBox';
    desc.textContent = step.text;
    byId('legend').hidden = false;
    playBtn.disabled = false;
    playBtn.textContent = s.playing ? '⏸ Пауза' : (s.idx >= last ? '▶ Запустить заново' : '▶ Продолжить');
    stepBtn.disabled = endBtn.disabled = s.idx >= last;
    backBtn.disabled = s.idx === 0;
    resetBtn.disabled = false;

    // Список шагов
    list.innerHTML = '';
    s.steps.forEach((st, i) => {
      const item = document.createElement('div');
      item.className = 'stepItem' + (i === s.idx ? ' current' : '');
      item.innerHTML = '<span class="n"></span><span class="t"></span>';
      item.children[0].textContent = (i + 1) + '.';
      item.children[1].textContent = st.text;
      item.addEventListener('click', () => { setPlaying(false); s.idx = i; renderSessionUI(); renderCanvas(); });
      list.appendChild(item);
    });
    const cur = list.querySelector('.stepItem.current');
    if (cur) cur.scrollIntoView({ block: 'nearest' });

    renderStateRows(step);
  }

  function chipRow(container, values, headIndex) {
    container.innerHTML = '';
    if (!values.length) {
      const sp = document.createElement('span');
      sp.className = 'none';
      sp.textContent = '—';
      container.appendChild(sp);
      return;
    }
    values.forEach((id, i) => {
      const n = nodeById(id);
      const c = document.createElement('span');
      c.className = 'chip';
      c.textContent = n ? n.name : '?';
      if (i === headIndex) {
        c.style.borderColor = 'var(--accent)';
        c.style.color = 'var(--accent-ink)';
        c.title = container.id === 'stateAgenda' ? 'голова очереди' : 'вершина стека';
      }
      container.appendChild(c);
    });
  }

  function renderStateRows(step) {
    const agenda = byId('stateAgenda');
    const lbl = byId('stateAgendaLbl');
    lbl.textContent = S.algo === 'bfs' ? 'Очередь' : 'Стек (путь)';
    if (!step) {
      chipRow(agenda, [], -1);
      chipRow(byId('stateVisited'), [], -1);
      chipRow(byId('stateOrder'), [], -1);
      return;
    }
    const head = S.algo === 'bfs' ? 0 : step.agenda.length - 1;
    chipRow(agenda, step.agenda, step.agenda.length ? head : -1);
    chipRow(byId('stateVisited'), step.visited, -1);
    chipRow(byId('stateOrder'), step.order, -1);
  }

  /* ---------- Левая панель: пресеты, файлы, матрица ---------- */

  async function populatePresets() {
    const sel = byId('presetSelect');
    sel.innerHTML = '';
    const o0 = document.createElement('option');
    o0.value = '';
    o0.textContent = '— выбери заготовку —';
    sel.appendChild(o0);
    try {
      S.presets = await App.api('/api/graphs');
      S.presets.forEach(p => {
        const o = document.createElement('option');
        o.value = p.fileName;
        o.textContent = p.title;
        sel.appendChild(o);
      });
    } catch (e) {
      const o = document.createElement('option');
      o.textContent = 'список недоступен';
      o.value = '';
      sel.appendChild(o);
    }
  }

  async function loadPreset(fileName, silent) {
    try {
      const view = await App.api('/api/graphs/preset', { fileName });
      S.graph = view.graph;
      S.adj = view.adj;
      S.inc = view.inc;
      S.sel = null;
      S.presetChoice = fileName;
      byId('presetSelect').value = fileName;
      byId('matrixType').value = view.type === 'inc' ? 'inc' : 'adj';
      byId('matrixInput').value = view.matrixText;
      setDirectedUI(S.graph.directed);
      updateMatrixHints();
      App.hideMatrixErrors();
      renderAll();
      saveState();
      if (!silent) App.toast(view.message);
    } catch (err) {
      App.toast(err.message, true);
    }
  }

  function setDirectedUI(d) {
    byId('dirUndirected').classList.toggle('active', !d);
    byId('dirDirected').classList.toggle('active', d);
  }

  async function setDirected(d) {
    if (!S.graph || d === S.graph.directed) return;
    try {
      const view = await editReq({ graph: S.graph, op: 'setDirected', directed: d });
      applyView(view);
    } catch (err) { App.toast(err.message, true); }
  }

  function updateMatrixHints() {
    const type = byId('matrixType').value;
    const ta = byId('matrixInput');
    const hint = byId('matrixFormatHint');
    if (type === 'adj') {
      hint.textContent = 'Целые числа, разделённые пробелом, запятой или «;»; 0 — ребра нет, остальное — вес. ' +
        'Можно добавить строку-заголовок и метки строк. Симметричная матрица = неориентированный граф.';
      ta.placeholder = 'Например:\n  A B C\nA 0 4 2\nB 4 0 0\nC 2 0 0';
    } else {
      hint.textContent = 'Строки — вершины, столбцы — рёбра. Неориентированный граф: в столбце две «1». ' +
        'Ориентированный: «1» — исток, «−1» — сток. Веса инцидентность не передаёт — рёбра получат вес 1.';
      ta.placeholder = 'Например (2 ребра: A–B, B–C):\n  e1 e2\nA 1 0\nB 1 1\nC 0 1';
    }
  }

  async function applyMatrixInput() {
    const type = byId('matrixType').value;
    const text = byId('matrixInput').value;
    try {
      const view = await App.api('/api/graphs/apply', { text, type });
      S.sel = null;
      S.presetChoice = '';
      byId('presetSelect').value = '';
      byId('matrixType').value = type;
      byId('matrixInput').value = text;
      setDirectedUI(view.graph.directed);
      updateMatrixHints();
      App.hideMatrixErrors();
      applyView(view, { keepMatrixInput: true, silent: true }); // только что применили свою матрицу — не перезаписываем ввод
      const w = (view.warnings || []).join(' ');
      App.toast(view.message + (w ? ' ' + w : ''));
    } catch (err) {
      if (err.errors) {
        App.showMatrixErrors('В матрице найдены ошибки:', err.errors);
        App.toast('Матрица не применена — исправь ошибки в таблице', true);
      } else {
        App.toast(err.message, true);
      }
    }
  }

  async function handleLoadedFile(fname, text) {
    try {
      const view = await App.api('/api/graphs/import', { fileName: fname, text });
      S.sel = null;
      S.presetChoice = '';
      byId('presetSelect').value = '';
      byId('matrixType').value = view.type === 'inc' ? 'inc' : 'adj';
      byId('matrixInput').value = view.matrixText;
      setDirectedUI(view.graph.directed);
      updateMatrixHints();
      App.hideMatrixErrors();
      applyView(view);
    } catch (err) {
      if (err.errors) {
        App.showMatrixErrors('Файл не распознан ни как граф, ни как матрица:', err.errors);
      } else {
        App.toast(err.message, true);
      }
    }
  }

  /* ---------- Общая перерисовка ---------- */

  function renderAll() {
    if (!S.graph) return;
    renderCanvas();
    renderMatrices();
    updateStartSelect();
    renderSessionUI();
  }

  /* ---------- Инициализация ---------- */

  async function init() {
    updateMatrixHints();

    // Режимы
    document.querySelectorAll('#modeSwitch .seg').forEach(b => b.addEventListener('click', () => setMode(b.dataset.mode)));

    // Панель свойств
    byId('selDeleteBtn').addEventListener('click', () => deleteSelected('only'));
    byId('selCascadeBtn').addEventListener('click', () => deleteSelected('cascade'));
    byId('selName').addEventListener('keydown', ev => { if (ev.key === 'Enter') ev.target.blur(); });
    byId('selName').addEventListener('blur', async () => {
      if (!S.sel || S.sel.type !== 'node' || !S.graph) return;
      const n = nodeById(S.sel.id);
      if (!n) return;
      const nm = byId('selName').value.trim();
      if (nm === n.name) return;
      try {
        const view = await editReq({ graph: S.graph, op: 'renameNode', id: n.id, name: nm });
        applyView(view);
      } catch (err) {
        App.toast(err.message, true);
        byId('selName').value = n.name;
      }
    });
    byId('selWeight').addEventListener('keydown', ev => { if (ev.key === 'Enter') ev.target.blur(); });
    byId('selWeight').addEventListener('blur', async () => {
      if (!S.sel || S.sel.type !== 'edge' || !S.graph) return;
      const e = edgeById(S.sel.id);
      if (!e) return;
      const v = parseInt(byId('selWeight').value, 10);
      if (!Number.isInteger(v) || v < 1 || v > 999) {
        App.toast('Вес ребра — целое число от 1 до 999 (0 в матрице смежности значит «ребра нет»).', true);
        byId('selWeight').value = e.w;
        return;
      }
      if (v === e.w) return;
      try {
        const view = await editReq({ graph: S.graph, op: 'setWeight', id: e.id, w: v });
        applyView(view);
      } catch (err) {
        App.toast(err.message, true);
        byId('selWeight').value = e.w;
      }
    });
    byId('selFlipBtn').addEventListener('click', async () => {
      if (!S.sel || S.sel.type !== 'edge' || !S.graph || !S.graph.directed) return;
      try {
        const view = await editReq({ graph: S.graph, op: 'flipEdge', id: S.sel.id });
        applyView(view);
      } catch (err) { App.toast(err.message, true); }
    });

    // Канвас
    wireCanvas();

    // Тип графа
    byId('dirUndirected').addEventListener('click', () => setDirected(false));
    byId('dirDirected').addEventListener('click', () => setDirected(true));

    // Пресеты
    byId('presetSelect').addEventListener('change', ev => { if (ev.target.value) loadPreset(ev.target.value); });

    // Матрица
    byId('matrixType').addEventListener('change', () => { updateMatrixHints(); });
    byId('applyMatrixBtn').addEventListener('click', applyMatrixInput);

    // Файлы
    byId('saveJsonBtn').addEventListener('click', async () => {
      if (!S.graph.nodes.length) { App.toast('Граф пуст — сохранять нечего', true); return; }
      try {
        const res = await App.api('/api/graphs/export', { graph: S.graph, format: 'json' });
        App.downloadFile(res.fileName, res.content, res.mime, false);
        App.toast('Граф сохранён в ' + res.fileName);
      } catch (err) { App.toast(err.message, true); }
    });
    byId('saveAdjCsvBtn').addEventListener('click', async () => {
      if (!S.graph.nodes.length) { App.toast('Граф пуст — сохранять нечего', true); return; }
      try {
        const res = await App.api('/api/graphs/export', { graph: S.graph, format: 'adj' });
        App.downloadFile(res.fileName, res.content, res.mime, true);
        App.toast('Матрица смежности сохранена в ' + res.fileName);
      } catch (err) { App.toast(err.message, true); }
    });
    byId('saveIncCsvBtn').addEventListener('click', async () => {
      if (!S.graph.nodes.length) { App.toast('Граф пуст — сохранять нечего', true); return; }
      try {
        const res = await App.api('/api/graphs/export', { graph: S.graph, format: 'inc' });
        App.downloadFile(res.fileName, res.content, res.mime, true);
        App.toast('Матрица инцидентности сохранена в ' + res.fileName);
      } catch (err) { App.toast(err.message, true); }
    });
    byId('loadFileBtn').addEventListener('click', () => byId('fileInput').click());
    byId('fileInput').addEventListener('change', ev => {
      const f = ev.target.files && ev.target.files[0];
      if (!f) return;
      const reader = new FileReader();
      reader.onload = () => { handleLoadedFile(f.name, String(reader.result)); ev.target.value = ''; };
      reader.onerror = () => { App.toast('Не удалось прочитать файл', true); };
      reader.readAsText(f);
    });

    // Очистка (тип графа сохраняется)
    byId('clearGraphBtn').addEventListener('click', async () => {
      if (S.graph.nodes.length && !window.confirm('Удалить все вершины и рёбра?')) return;
      S.sel = null;
      S.presetChoice = '';
      byId('presetSelect').value = '';
      try {
        const view = await editReq({ graph: S.graph, op: 'clear' });
        applyView(view);
      } catch (err) { App.toast(err.message, true); }
    });

    // Обход
    byId('algoBfs').addEventListener('click', () => setAlgo('bfs'));
    byId('algoDfs').addEventListener('click', () => setAlgo('dfs'));
    byId('startSelect').addEventListener('change', () => {
      if (S.session) { resetSession(); ensureSession(); }
      updateSelBar();       // пересчитать подсказку «с потомками» от новой стартовой вершины
      renderAll();
    });
    byId('playBtn').addEventListener('click', async () => {
      const s = await ensureSession();
      if (!s) return;
      if (s.playing) { setPlaying(false); }
      else {
        if (s.idx >= s.steps.length - 1) s.idx = 0;
        setPlaying(true);
        renderSessionUI(); renderCanvas();
      }
    });
    byId('stepBtn').addEventListener('click', async () => {
      const fresh = !S.session;
      const s = await ensureSession();
      if (!s) return;
      setPlaying(false);
      if (!fresh && s.idx < s.steps.length - 1) s.idx++;
      renderSessionUI(); renderCanvas();
    });
    byId('endBtn').addEventListener('click', async () => {
      const s = await ensureSession();
      if (!s) return;
      setPlaying(false);
      s.idx = s.steps.length - 1;
      renderSessionUI(); renderCanvas();
    });
    byId('backBtn').addEventListener('click', () => {
      const s = S.session;
      if (!s) return;
      setPlaying(false);
      if (s.idx > 0) { s.idx--; renderSessionUI(); renderCanvas(); }
    });
    byId('resetBtn').addEventListener('click', () => { resetSession(); renderAll(); });
    byId('delayRange').addEventListener('input', ev => { S.delay = parseInt(ev.target.value, 10); byId('delayVal').textContent = S.delay; });

    // Стартовый граф: из черновика браузера или первый пресет
    await populatePresets();
    const draft = restoreState();
    if (draft) {
      try {
        const view = await App.api('/api/graph/view', { graph: draft });
        S.graph = view.graph;
        S.adj = view.adj;
        S.inc = view.inc;
        byId('matrixInput').value = view.matrixText;
        setDirectedUI(S.graph.directed);
        renderAll();
        return;
      } catch (e) { /* черновик повреждён — загрузим пресет */ }
    }
    if (S.presets.length) await loadPreset(S.presets[0].fileName, true);
    renderAll();
  }

  function setAlgo(algo) {
    S.algo = algo;
    byId('algoBfs').classList.toggle('active', algo === 'bfs');
    byId('algoDfs').classList.toggle('active', algo === 'dfs');
    if (S.session) { resetSession(); ensureSession(); }
    renderAll();
  }

  return { init };

})();
