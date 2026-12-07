'use strict';
/* ============================================================
   Лабораторная работа №5 · Вкладка «Задание 3»: минимальное
   остовное дерево (алгоритмы Прима и Краскала). Редактор графа —
   тот же, что в задании 1; вычисления (проверки ввода, трассировка
   алгоритмов, сохранение дерева в файл) выполняются на сервере
   через API; здесь — отрисовка канваса, таблиц и воспроизведение
   шагов алгоритма.
   ============================================================ */

const MstTab = (() => {

  const S = {
    graph: null,          // состояние графа с сервера: {directed, nodes, edges, seqNode, seqEdge}
    adj: null,            // матрица смежности (DTO с сервера)
    inc: null,            // матрица инцидентности (DTO с сервера)
    sel: null,            // {type:'node'|'edge', id} | null
    mode: 'select',       // select | addNode | addEdge
    pendingFrom: null,    // вершина-исток в режиме «+ Ребро»
    mouse: { x: 500, y: 300 },
    algo: 'prim',         // prim | kruskal
    session: null,        // {steps, idx, playing, timer}
    sessionCache: new Map(), // ключ (граф+алгоритм+старт) -> {steps, idx} — шаги переживают смену старта/алгоритма
    delay: 400,
    drag: null,           // активное перетаскивание вершины
    pan: null,            // активное перетаскивание полотна (пан)
    view: { k: 1, tx: 0, ty: 0 }, // масштаб и сдвиг полотна
    presetChoice: '',     // выбранный пресет в списке
    presetSigs: {},       // fileName -> сигнатура матрицы пресета (для «Пользовательская»)
    presets: []           // список пресетов с сервера
  };

  const STORE_KEY = 'lab5.mst.v2';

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

  function nodeName(id) { const n = nodeById(id); return n ? n.name : '?'; }
  /** Подпись ребра для чипов и таблиц: A—B (вес) — направление не учитывается. */
  function edgeLabel(e) { return nodeName(e.from) + '—' + nodeName(e.to) + ' (' + e.w + ')'; }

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

  /** Убрать из сообщения упоминания ориентации — остовному дереву направление не важно. */
  function cleanOrientation(msg) {
    return String(msg || '').replace(/\s*\((?:не)?ориентированный\)/g, '');
  }
  function isOrientationMsg(s) {
    return /несимметричн|ориентированн/i.test(String(s || ''));
  }

  function applyView(view, opts) {
    opts = opts || {};
    // Каждая смена графа запоминается: «Отменить» возвращает предыдущее состояние целиком.
    // Сама отмена в историю не пишется — иначе повторные нажатия «Отменить» шагают туда-обратно.
    if (S.graph && !opts.noUndoPush) GraphUndo.pushStr(JSON.stringify(S.graph));
    S.graph = view.graph;
    S.adj = view.adj;
    S.inc = view.inc;
    if (S.sel) {
      // выбранная вершина/ребро могли исчезнуть
      const ok = S.sel.type === 'node' ? nodeById(S.sel.id) : edgeById(S.sel.id);
      if (!ok) S.sel = null;
    }
    resetSession();
    saveState();
    renderAll();
    syncGridFromGraph();
    if (!opts.silent) {
      let msg = cleanOrientation(view.message);
      const warns = (view.warnings || []).filter(w => !isOrientationMsg(w));
      if (warns.length) msg += (msg ? ' ' : '') + warns.join(' ');
      if (msg) App.toast(msg);
    }
    updateSelBar();
  }

  function resetSession() {
    if (S.session && S.session.timer) clearTimeout(S.session.timer);
    S.session = null;
  }

  /* ---------- Отмена действий с графом (кнопка в тулбаре канваса) ---------- */

  const GraphUndo = {
    stack: [],
    sync() { const b = byId('mUndoBtn'); if (b) b.disabled = this.stack.length === 0; },
    pushStr(str) {
      if (this.stack.length && this.stack[this.stack.length - 1] === str) return; // без дублей подряд
      this.stack.push(str);
      if (this.stack.length > 30) this.stack.shift();
      this.sync();
    },
    pop() {
      const s = this.stack.pop();
      this.sync();
      return s ? JSON.parse(s) : null;
    }
  };

  async function undoGraph() {
    const g = GraphUndo.pop();
    if (!g) return;
    try {
      const view = await App.api('/api/graph/view', { graph: g });
      applyView(view, { silent: true, noUndoPush: true });
      App.toast('Действие отменено');
    } catch (err) { App.toast(err.message, true); }
  }

  /* ---------- Редактор матрицы: таблица из ячеек ---------- */

  const Grid = {
    rowLabels: [],
    colLabels: [],
    cells: [[]]           // строки × столбцы, значения — строки (пусто = 0)
  };

  const GridHistory = {
    stack: [],
    sync() { byId('mUndoMatrixBtn').disabled = this.stack.length === 0; },
    push(state) {
      this.stack.push(JSON.stringify(state));
      if (this.stack.length > 60) this.stack.shift();
      this.sync();
    },
    pop() {
      const s = this.stack.pop();
      this.sync();
      return s ? JSON.parse(s) : null;
    }
  };

  function gridSnapshot() {
    return {
      type: byId('mMatrixType').value,
      rowLabels: Grid.rowLabels.slice(),
      colLabels: Grid.colLabels.slice(),
      cells: Grid.cells.map(r => r.slice())
    };
  }

  /** Снимок сетки с явным типом — чтобы «Отменить» возвращало и тип селекта. */
  function snapshotWith(type) {
    return {
      type,
      rowLabels: Grid.rowLabels.slice(),
      colLabels: Grid.colLabels.slice(),
      cells: Grid.cells.map(r => r.slice())
    };
  }

  function gridContentKey() {
    return JSON.stringify([byId('mMatrixType').value, Grid.rowLabels, Grid.colLabels, Grid.cells]);
  }

  /** Ключ содержимого сетки для заданного типа (для сравнения «грязная ли сетка»). */
  function gridKeyWithType(type) {
    return JSON.stringify([type, Grid.rowLabels, Grid.colLabels, Grid.cells]);
  }

  /** Ключ матрицы текущего графа для заданного типа. */
  function graphMatrixKey(type) {
    const m = type === 'adj' ? S.adj : S.inc;
    return JSON.stringify([type, m.rows, m.cols, m.data.map(row => row.map(String))]);
  }

  /** Синхронизировать сетку с текущим графом (по выбранному типу матрицы).
      Предыдущее состояние попадает в историю «Отменить». */
  function syncGridFromGraph(pushState) {
    const type = byId('mMatrixType').value;
    const m = type === 'adj' ? S.adj : S.inc;
    const next = {
      rowLabels: m.rows.slice(),
      colLabels: m.cols.slice(),
      cells: m.data.map(row => row.map(String))
    };
    const before = pushState || gridSnapshot();
    const changed = gridContentKey() !== JSON.stringify([type, next.rowLabels, next.colLabels, next.cells]);
    if (changed) GridHistory.push(before);
    Grid.rowLabels = next.rowLabels;
    Grid.colLabels = next.colLabels;
    Grid.cells = next.cells;
    renderGrid();
  }

  function gridNextVertexName() {
    let max = 0;
    for (const nm of Grid.rowLabels) {
      const t = String(nm).trim();
      if (/^[0-9]+$/.test(t)) {
        const v = parseInt(t, 10);
        if (v > max) max = v;
      }
    }
    return String(max + 1);
  }

  function gridAddVertex() {
    GridHistory.push(gridSnapshot());
    const name = gridNextVertexName();
    if (byId('mMatrixType').value === 'adj') {
      // смежность — квадратная: новая вершина это строка И столбец
      Grid.rowLabels.push(name);
      Grid.colLabels.push(name);
      Grid.cells.forEach(row => row.push('0'));
      Grid.cells.push(Grid.colLabels.map(() => '0'));
    } else {
      Grid.rowLabels.push(name);
      Grid.cells.push(Grid.colLabels.map(() => '0'));
    }
    renderGrid();
  }

  function gridDelVertex() {
    if (!Grid.rowLabels.length) return;
    GridHistory.push(gridSnapshot());
    Grid.rowLabels.pop();
    Grid.cells.pop();
    if (byId('mMatrixType').value === 'adj') {
      Grid.colLabels.pop();
      Grid.cells.forEach(row => row.pop());
    }
    renderGrid();
  }

  function gridAddEdge() {
    GridHistory.push(gridSnapshot());
    Grid.colLabels.push('e' + (Grid.colLabels.length + 1));
    Grid.cells.forEach((row, r) => row.push(r < 2 ? '1' : '0'));
    renderGrid();
  }

  function gridDelEdge() {
    if (!Grid.colLabels.length) return;
    GridHistory.push(gridSnapshot());
    Grid.colLabels.pop();
    Grid.cells.forEach(row => row.pop());
    renderGrid();
  }

  function renderGrid() {
    const host = byId('mGridHost');
    const type = byId('mMatrixType').value;
    const nR = Grid.rowLabels.length, nC = Grid.colLabels.length;
    host.innerHTML = '';
    if (nR === 0 && nC === 0) {
      const p = document.createElement('p');
      p.className = 'gridEmpty';
      p.textContent = 'Пусто — добавьте вершину кнопкой «＋ Вершина»';
      host.appendChild(p);
      return;
    }
    const table = document.createElement('table');
    table.className = 'gridEdit';
    table.id = 'mGridTable';
    const headRow = table.createTHead().insertRow();
    const corner = document.createElement('th');
    corner.className = 'corner';
    corner.textContent = type === 'adj' ? 'из \\ в' : 'вершина \\ ребро';
    headRow.appendChild(corner);
    for (let c = 0; c < nC; c++) {
      const th = document.createElement('th');
      const inp = document.createElement('input');
      inp.type = 'text';
      inp.className = 'cellLbl';
      inp.maxLength = 12;
      inp.value = Grid.colLabels[c];
      inp.dataset.c = c;
      inp.dataset.kind = 'col';
      th.appendChild(inp);
      headRow.appendChild(th);
    }
    const body = table.createTBody();
    for (let r = 0; r < nR; r++) {
      const row = body.insertRow();
      const th = document.createElement('th');
      const lbl = document.createElement('input');
      lbl.type = 'text';
      lbl.className = 'cellLbl';
      lbl.maxLength = 12;
      lbl.value = Grid.rowLabels[r];
      lbl.dataset.r = r;
      lbl.dataset.kind = 'row';
      th.appendChild(lbl);
      row.appendChild(th);
      for (let c = 0; c < nC; c++) {
        const td = row.insertCell();
        const inp = document.createElement('input');
        inp.type = 'text';
        inp.inputMode = 'numeric';
        inp.className = 'cellNum';
        inp.value = Grid.cells[r][c];
        inp.dataset.r = r;
        inp.dataset.c = c;
        if (type === 'adj' && r === c) {
          td.className = 'diag';
          inp.title = 'Петля не поддерживается — на диагонали должен быть 0';
        }
        if (inp.value.trim() === '' || inp.value.trim() === '0') inp.classList.add('zero');
        td.appendChild(inp);
      }
    }
    host.appendChild(table);
  }

  function wireGrid() {
    // Каждое изменение сетки — отдельный шаг «Отменить»: снимок берём при входе в ячейку,
    // поэтому одно поле ввода = один шаг истории, а не каждый символ.
    byId('mGridHost').addEventListener('focusin', ev => {
      const t = ev.target;
      if (t.classList && (t.classList.contains('cellNum') || t.classList.contains('cellLbl'))) {
        GridHistory.push(gridSnapshot());
      }
    });
    byId('mGridHost').addEventListener('input', ev => {
      const t = ev.target;
      if (t.classList.contains('cellLbl')) {
        t.value = t.value.replace(/\s+/g, ''); // имена без пробелов — их режет парсер таблиц
        if (t.dataset.kind === 'col') Grid.colLabels[Number(t.dataset.c)] = t.value;
        else Grid.rowLabels[Number(t.dataset.r)] = t.value;
        return;
      }
      if (t.classList.contains('cellNum')) {
        Grid.cells[Number(t.dataset.r)][Number(t.dataset.c)] = t.value;
        t.classList.toggle('zero', t.value.trim() === '' || t.value.trim() === '0');
      }
    });
    byId('mGridAddVertex').addEventListener('click', gridAddVertex);
    byId('mGridDelVertex').addEventListener('click', gridDelVertex);
    byId('mGridAddEdge').addEventListener('click', gridAddEdge);
    byId('mGridDelEdge').addEventListener('click', gridDelEdge);
  }

  function updateGridToolbar() {
    const inc = byId('mMatrixType').value === 'inc';
    byId('mGridAddEdge').hidden = !inc;
    byId('mGridDelEdge').hidden = !inc;
  }

  /** Текст матрицы из ячеек — для отправки на сервер (пустая клетка = 0). */
  function gridToText() {
    const val = v => { const t = String(v).trim(); return t === '' ? '0' : t; };
    const lbl = v => String(v).trim();
    const lines = [];
    if (Grid.colLabels.length)
      lines.push(Grid.colLabels.map(lbl).join(' '));
    for (let r = 0; r < Grid.rowLabels.length; r++)
      lines.push(lbl(Grid.rowLabels[r]) + ' ' + Grid.cells[r].map(val).join(' '));
    return lines.join('\n');
  }

  /** Применить матрицу из сетки. quiet — без тоста об успехе (например, при смене типа). */
  async function applyGridMatrix(opts) {
    opts = opts || {};
    const type = byId('mMatrixType').value;
    const text = gridToText();
    try {
      const view = await App.api('/api/graphs/apply', { text, type });
      S.sel = null;
      App.hideMatrixErrors();
      applyView(view, { silent: true });
      matchPresetForView(view);
      if (!opts.quiet) {
        const warns = (view.warnings || []).filter(w => !isOrientationMsg(w));
        const msg = cleanOrientation(view.message) + (warns.length ? ' ' + warns.join(' ') : '');
        if (msg.trim()) App.toast(msg);
      }
      return true;
    } catch (err) {
      if (err.errors) {
        App.showMatrixErrors('В матрице найдены ошибки:', err.errors);
        App.toast('Матрица не применена — исправь ошибки в таблице', true);
      } else {
        App.toast(err.message, true);
      }
      return false;
    }
  }

  /** Совпадает ли применённая матрица с какой-то заготовкой: да — показать её в списке,
      нет — «Пользовательская». Сигнатуры пресетов считываются один раз и кэшируются. */
  async function matchPresetForView(view) {
    const sel = byId('mPresetSelect');
    let userOpt = sel.querySelector('option[value="__user"]');
    if (!userOpt) {
      userOpt = document.createElement('option');
      userOpt.value = '__user';
      userOpt.hidden = true;
      userOpt.textContent = 'Пользовательская';
      sel.appendChild(userOpt);
    }
    const sig = JSON.stringify([view.matrixText, view.graph.directed]);
    try {
      const need = S.presets.filter(p => S.presetSigs[p.fileName] === undefined);
      await Promise.all(need.map(p =>
        App.api('/api/graphs/preset', { fileName: p.fileName })
          .then(v => { S.presetSigs[p.fileName] = JSON.stringify([v.matrixText, v.graph.directed]); })
          .catch(() => { S.presetSigs[p.fileName] = null; })
      ));
    } catch (e) { /* совпадение не найдено — останется «Пользовательская» */ }
    const hit = S.presets.find(p => S.presetSigs[p.fileName] === sig);
    S.presetChoice = hit ? hit.fileName : '__user';
    sel.value = S.presetChoice;
  }

  function undoGrid() {
    let st = GridHistory.pop();
    // Пропускаем записи без изменений (снимок при фокусе без правки, повторные синхронизации).
    while (st && gridKeyWithType(st.type) === JSON.stringify([st.type, st.rowLabels, st.colLabels, st.cells])) {
      st = GridHistory.pop();
    }
    if (!st) { GridHistory.sync(); return; }
    byId('mMatrixType').value = st.type;
    updateMatrixHints();
    updateGridToolbar();
    Grid.rowLabels = st.rowLabels.slice();
    Grid.colLabels = st.colLabels.slice();
    Grid.cells = st.cells.map(r => r.slice());
    renderGrid();
    App.hideMatrixErrors();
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
    // Остовному дереву направление не важно: встречные дуги рисуем без разворота,
    // но чуть разводим, чтобы обе были видны.
    const anti = S.graph.edges.some(x => x.id !== e.id && ((x.from === e.to && x.to === e.from)));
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
    const svg = byId('mCanvas');
    const pt = svg.createSVGPoint();
    pt.x = evt.clientX; pt.y = evt.clientY;
    const m = svg.getScreenCTM();
    if (!m) return { x: 0, y: 0 };
    const p = pt.matrixTransform(m.inverse());
    return { x: p.x, y: p.y };
  }

  /* ---------- Пан и зум полотна ---------- */

  function worldFromEvent(evt) {
    const p = svgPoint(evt);
    const v = S.view;
    return { x: (p.x - v.tx) / v.k, y: (p.y - v.ty) / v.k };
  }

  function applyViewTransform() {
    const v = S.view;
    byId('mWorld').setAttribute('transform', 'translate(' + v.tx + ' ' + v.ty + ') scale(' + v.k + ')');
  }

  function clampView() {
    const v = S.view;
    // полотно не должно улетать совсем: часть поля всегда видна
    v.tx = Math.max(100 - 1000 * v.k, Math.min(900, v.tx));
    v.ty = Math.max(100 - 620 * v.k, Math.min(520, v.ty));
  }

  function zoomAt(px, py, factor) {
    const v = S.view;
    const nk = Math.max(0.4, Math.min(2.5, v.k * factor));
    if (nk === v.k) return;
    const f = nk / v.k;
    v.tx = px - (px - v.tx) * f;
    v.ty = py - (py - v.ty) * f;
    v.k = nk;
    clampView();
    applyViewTransform();
  }

  function resetView() {
    S.view = { k: 1, tx: 0, ty: 0 };
    applyViewTransform();
  }

  function startPan(ev) {
    const p = svgPoint(ev);
    S.pan = { sx: p.x, sy: p.y, tx0: S.view.tx, ty0: S.view.ty, moved: false };
    try { byId('mCanvas').setPointerCapture(ev.pointerId); } catch (e) { /* синтетические события — захват не нужен */ }
    byId('mCanvas').classList.add('panning');
  }

  function endPan() {
    S.pan = null;
    byId('mCanvas').classList.remove('panning');
  }

  /* ---------- Отрисовка канваса ---------- */

  function currentStep() {
    return S.session && S.session.steps[S.session.idx] ? S.session.steps[S.session.idx] : null;
  }

  function renderCanvas() {
    const g = S.graph;
    const gE = byId('mGEdges'), gN = byId('mGNodes'), gP = byId('mGPreview');
    gE.innerHTML = ''; gN.innerHTML = ''; gP.innerHTML = '';
    byId('mEmptyHint').setAttribute('visibility', g.nodes.length ? 'hidden' : 'visible');

    const step = currentStep();
    const inTreeSet = new Set(step ? step.inTree : []);
    const candSet = new Set(step ? step.candidates : []);
    const rejSet = new Set(step ? step.rejected : []);
    const treeSet = new Set(step ? step.treeEdges : []);
    // Узлы «на границе дерева»: концы рёбер-кандидатов, ещё не взятые в дерево
    const frontierSet = new Set();
    (step ? step.candidates : []).forEach(eid => {
      const e = edgeById(eid);
      if (!e) return;
      if (!inTreeSet.has(e.from)) frontierSet.add(e.from);
      if (!inTreeSet.has(e.to)) frontierSet.add(e.to);
    });

    // Рёбра
    for (const e of g.edges) {
      const geo = edgeGeometry(e);
      if (!geo) continue;
      const isTree = treeSet.has(e.id);
      const isCand = candSet.has(e.id);
      const isRej = rejSet.has(e.id);
      const isActive = !!(step && step.activeEdgeId === e.id);
      const cls = ['svgEdge'];
      if (S.sel && S.sel.type === 'edge' && S.sel.id === e.id) cls.push('sel');
      if (isTree) cls.push('tree');
      if (isRej && !isTree) cls.push('rejected');
      if (isActive) cls.push(step.edgeKind === 'skip' ? 'rejected' : 'active');
      const grp = svgEl('g', { class: cls.join(' ') });

      const line = svgEl('path', { class: 'line', d: geo.d });
      // стрелок нет: остовное дерево строится для неориентированного графа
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
        class: 'svgEdgeLabel' + (isTree ? ' tree' : '') +
          (isActive ? ' ' + (step.edgeKind === 'skip' ? 'rejected' : 'active') : '') +
          (!isTree && !isActive && isCand ? ' cand' : '') +
          (!isTree && !isActive && isRej ? ' rejected' : '')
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
      else if (frontierSet.has(n.id)) cls.push('frontier');
      else if (inTreeSet.has(n.id)) cls.push('visited');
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

      grp.style.cursor = S.mode === 'select' ? 'move' : 'pointer';
      // Слушатели на всей группе вершины: зацепиться и потянуть можно за любую её «часть».
      grp.addEventListener('pointerdown', ev => onNodePointerDown(ev, n.id));
      grp.addEventListener('dblclick', () => onNodeDblClick(n.id));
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
        App.toast('Первая вершина: ' + nodeName(id) + ' — теперь щёлкни по второй вершине');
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
    const p = worldFromEvent(ev);
    S.drag = { id, offX: p.x - n.x, offY: p.y - n.y, moved: false, sx: p.x, sy: p.y };
    try { byId('mCanvas').setPointerCapture(ev.pointerId); } catch (e) { /* синтетические события — захват не нужен */ }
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
    byId('mSelName').focus();
    byId('mSelName').select();
  }

  function onEdgePointerDown(ev) {
    if (S.mode !== 'select') return;
    ev.stopPropagation();
    const id = Number(ev.target.dataset.edgeId);
    S.sel = { type: 'edge', id };
    updateSelBar();
    renderCanvas();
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
    const svg = byId('mCanvas');
    svg.addEventListener('pointerdown', ev => {
      if (ev.button === 1) {
        // Средняя кнопка мыши — пан из любого места поля.
        ev.preventDefault();
        startPan(ev);
        return;
      }
      const onBg = ev.target === svg || ev.target.tagName.toLowerCase() === 'rect' || ev.target.id === 'mEmptyHint';
      if (!onBg) return;
      if (S.mode === 'addNode') {
        addNodeAt(worldFromEvent(ev));
        return;
      }
      if (S.mode === 'addEdge') {
        if (S.pendingFrom !== null) { S.pendingFrom = null; renderCanvas(); }
        return;
      }
      // Режим «Выбор»: тянем фон — двигаем полотно; щелчок без движения снимет выделение (см. pointerup).
      startPan(ev);
    });
    svg.addEventListener('pointermove', ev => {
      if (!S.graph) return;
      const p = worldFromEvent(ev);
      S.mouse = p;
      if (S.drag) {
        const n = nodeById(S.drag.id);
        if (!n) { S.drag = null; return; }
        const [cx, cy] = clampXY(p.x - S.drag.offX, p.y - S.drag.offY);
        if (Math.hypot(p.x - S.drag.sx, p.y - S.drag.sy) > 4) S.drag.moved = true;
        n.x = cx; n.y = cy;
        renderCanvas();
      } else if (S.pan) {
        const q = svgPoint(ev);
        if (Math.hypot(q.x - S.pan.sx, q.y - S.pan.sy) > 4) S.pan.moved = true;
        if (S.pan.moved) {
          S.view.tx = S.pan.tx0 + (q.x - S.pan.sx);
          S.view.ty = S.pan.ty0 + (q.y - S.pan.sy);
          clampView();
          applyViewTransform();
        }
      } else if (S.mode === 'addEdge' && S.pendingFrom !== null) {
        renderCanvas();
      }
    });
    svg.addEventListener('pointerup', ev => {
      if (S.drag) {
        const { id, moved } = S.drag;
        S.drag = null;
        if (moved) {
          // Перенос вершины не выделяет её: выделение ставится только кликом.
          saveState();
          renderCanvas();
        } else {
          S.sel = { type: 'node', id };
          updateSelBar();
          renderCanvas();
        }
      } else if (S.pan) {
        const wasClick = !S.pan.moved;
        const leftBtn = ev.button === 0;
        endPan();
        // щелчок фоном без движения — снять выделение (средняя кнопка панует, выделение не трогает)
        if (wasClick && leftBtn && S.mode === 'select' && S.sel) { S.sel = null; updateSelBar(); renderCanvas(); }
      }
    });
    svg.addEventListener('pointerleave', () => {
      if (S.drag) { S.drag = null; renderCanvas(); }
      if (S.pan) endPan();
    });
    svg.addEventListener('wheel', ev => {
      ev.preventDefault();
      const p = svgPoint(ev);
      zoomAt(p.x, p.y, ev.deltaY < 0 ? 1.15 : 1 / 1.15);
    }, { passive: false });
    svg.addEventListener('dblclick', ev => {
      if (!S.graph) return;
      if (ev.target === svg || ev.target.tagName.toLowerCase() === 'rect' || ev.target.id === 'mEmptyHint') {
        if (S.mode === 'select') addNodeAt(worldFromEvent(ev));
      }
    });
  }

  document.addEventListener('keydown', ev => {
    const tag = (document.activeElement && document.activeElement.tagName) || '';
    if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT') return;
    // Горячие клавиши работают, когда активна вкладка задания 3.
    if (!document.getElementById('tab-task3').classList.contains('active')) return;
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
    document.querySelectorAll('#mModeSwitch .seg').forEach(b => b.classList.toggle('active', b.dataset.mode === mode));
    const hints = {
      select: 'Перетаскивай вершины мышью, <b>двойной щелчок</b> по полю — новая вершина',
      addNode: 'Щёлкни по свободному месту — там появится вершина',
      addEdge: 'Щёлкни по первой вершине, затем по второй (<b>Esc</b> — отмена)'
    };
    byId('mModeHint').innerHTML = hints[mode] || '';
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
      byId('mSelCascadeBtn').textContent = doomed.length
        ? 'Удалить с потомками (' + doomed.length + ')'
        : 'Удалить с потомками';
      byId('mSelCascadeBtn').hidden = false;
      byId('mSelHint').textContent = sel.type === 'node'
        ? (doomed.length
          ? '«С потомками»: вместе с ' + nodeName(sel.id) + ' исчезнут вершины, которые держатся только на ней: ' + doomed.join(', ') + '.'
          : '«С потомками»: потомков нет — удалится только сама вершина (с её рёбрами).')
        : (doomed.length
          ? '«С потомками»: после удаления ребра потеряют связь с остальным графом и исчезнут: ' + doomed.join(', ') + '.'
          : '«С потомками»: «висящей» части нет — удалится только само ребро.');
    } catch (e) { /* оценки нет — кнопка просто без счётчика */ }
  }

  function updateSelBar() {
    const bar = byId('mSelBar');
    if (!S.sel || !S.graph) { bar.hidden = true; return; }
    if (S.sel.type === 'node') {
      const n = nodeById(S.sel.id);
      if (!n) { S.sel = null; bar.hidden = true; return; }
      bar.hidden = false;
      byId('mSelTitle').textContent = 'Выбрана вершина ' + n.name;
      byId('mSelNameField').hidden = false;
      byId('mSelName').value = n.name;
      byId('mSelWeightField').hidden = true;
      byId('mSelDeleteBtn').textContent = 'Удалить только вершину';
      byId('mSelCascadeBtn').textContent = 'Удалить с потомками';
      byId('mSelCascadeBtn').hidden = false;
      byId('mSelHint').textContent = 'Оцениваю «висящую» часть…';
    } else {
      const e = edgeById(S.sel.id);
      if (!e) { S.sel = null; bar.hidden = true; return; }
      bar.hidden = false;
      byId('mSelTitle').textContent = 'Выбрано ребро ' + nodeName(e.from) + ' — ' + nodeName(e.to) + ' (вес ' + e.w + ')';
      byId('mSelNameField').hidden = true;
      byId('mSelWeightField').hidden = false;
      byId('mSelWeight').value = e.w;
      byId('mSelDeleteBtn').textContent = 'Удалить только ребро';
      byId('mSelCascadeBtn').textContent = 'Удалить с потомками';
      byId('mSelCascadeBtn').hidden = false;
      byId('mSelHint').textContent = 'Оцениваю «висящую» часть…';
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

  /* ---------- Матрица смежности и таблица дерева ---------- */

  function renderMatrices() {
    const adjWrap = byId('mAdjTable'), treeWrap = byId('mTreeTable');
    adjWrap.innerHTML = '';

    if (!S.graph.nodes.length) {
      adjWrap.innerHTML = '<p class="mHint" style="padding:10px">Граф пуст — матрица появится, когда будут вершины.</p>';
      renderTreeTable(treeWrap, null);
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

    renderTreeTable(treeWrap, currentStep());
  }

  /** Таблица «Остовное дерево: рёбра» — рёбра дерева на текущем шаге и суммарный вес. */
  function renderTreeTable(wrap, step) {
    wrap.innerHTML = '';
    const hint = byId('mTreeHint');
    const treeIds = step ? step.treeEdges : [];
    hint.textContent = step
      ? 'Рёбра, попавшие в дерево к текущему шагу, и их веса; суммарный вес считается сервером на каждом шаге.'
      : 'Рёбра, попавшие в дерево на текущем шаге, и их веса.';
    if (!S.graph.nodes.length) {
      wrap.innerHTML = '<p class="mHint" style="padding:10px">Граф пуст — дерево появится после запуска алгоритма.</p>';
      return;
    }
    const t = document.createElement('table');
    t.className = 'matrix';
    const th = t.createTHead().insertRow();
    ['Ребро', 'Вес'].forEach(h => {
      const cell = document.createElement('th');
      cell.textContent = h;
      th.appendChild(cell);
    });
    const tb = t.createTBody();
    if (!treeIds.length) {
      const row = tb.insertRow();
      const td = row.insertCell();
      td.colSpan = 2;
      td.className = 'zero';
      td.textContent = 'Пока пусто — дерево ещё не начало расти';
    }
    treeIds.forEach(id => {
      const e = edgeById(id);
      if (!e) return;
      const row = tb.insertRow();
      row.insertCell().textContent = nodeName(e.from) + ' — ' + nodeName(e.to);
      const w = row.insertCell();
      w.textContent = e.w;
      w.className = 'wgt';
    });
    if (step) {
      const row = tb.insertRow();
      row.classList.add('hlTotal');
      row.insertCell().textContent = 'Суммарный вес';
      const w = row.insertCell();
      w.textContent = step.totalWeight;
      w.className = 'wgt';
    }
    wrap.appendChild(t);
  }

  /* ---------- Стартовая вершина и алгоритм ---------- */

  function currentStartId() {
    if (!S.graph || !S.graph.nodes.length) return null;
    const id = parseInt(byId('mStartSelect').value, 10);
    return nodeById(id) ? id : S.graph.nodes[0].id;
  }

  /* ---------- Кэш сессий: позиция шагов переживает смену старта,
     алгоритма и графа (возвращаешь прежние условия — возвращаются и шаги) ---------- */

  function graphSignature() {
    return JSON.stringify({
      d: S.graph.directed,
      n: S.graph.nodes.map(n => [n.id, n.name]),
      e: S.graph.edges.map(e => [e.id, e.from, e.to, e.w])
    });
  }

  function sessionKey() {
    // Краскалу стартовая вершина не важна — ключ без неё, чтобы выбор старта не сбрасывал шаги.
    const start = S.algo === 'kruskal' ? '-' : String(currentStartId());
    return graphSignature() + '|' + S.algo + '|' + start;
  }

  function stashSession() {
    if (!S.session) return;
    S.sessionCache.set(sessionKey(), { steps: S.session.steps, idx: S.session.idx });
    while (S.sessionCache.size > 12) S.sessionCache.delete(S.sessionCache.keys().next().value);
  }

  function updateStartSelect() {
    const sel = byId('mStartSelect');
    const prev = parseInt(sel.value, 10);
    sel.innerHTML = '';
    if (!S.graph.nodes.length) {
      const o = document.createElement('option');
      o.textContent = 'Граф пуст';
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
    const key = sessionKey();
    const cached = S.sessionCache.get(key);
    if (cached) {
      // Граф, алгоритм и стартовая вершина те же, что раньше, — возвращаем сохранённые шаги
      // вместе с положением, на котором пользователь остановился.
      S.session = {
        steps: cached.steps,
        idx: Math.max(0, Math.min(cached.idx, cached.steps.length - 1)),
        playing: false,
        timer: null
      };
      renderSessionUI();
      renderCanvas();
      renderMatrices();
      return S.session;
    }
    const startId = currentStartId();
    if (startId === null) { App.toast('Граф пуст — добавь вершины, затем запусти алгоритм', true); return null; }
    try {
      const res = await App.api('/api/mst/run', { graph: S.graph, algo: S.algo, startId });
      S.session = { steps: res.steps, idx: 0, playing: false, timer: null };
      renderSessionUI();
      renderCanvas();
      renderMatrices();
      return S.session;
    } catch (err) { App.toast(err.message, true); return null; }
  }

  function setPlaying(on) {
    const s = S.session;
    if (!s) return;
    s.playing = on;
    if (s.timer) { clearTimeout(s.timer); s.timer = null; }
    byId('mPlayBtn').textContent = on ? '⏸ Пауза' : (s.idx >= s.steps.length - 1 ? '▶ Запустить заново' : '▶ Продолжить');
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
        renderMatrices();
        scheduleTick();
      } else {
        setPlaying(false);
      }
    }, S.delay);
  }

  function renderSessionUI() {
    const s = S.session;
    const counter = byId('mStepCounter');
    const bar = byId('mProgressBar');
    const desc = byId('mDescBox');
    const list = byId('mStepList');
    const playBtn = byId('mPlayBtn'), stepBtn = byId('mStepBtn'), endBtn = byId('mEndBtn'), backBtn = byId('mBackBtn'), resetBtn = byId('mResetBtn');
    byId('mDelayVal').textContent = S.delay;

    if (!s) {
      counter.textContent = 'шаг 0 / 0';
      bar.style.width = '0';
      desc.className = 'descBox muted';
      desc.textContent = 'Выбери алгоритм справа и нажми «Запустить алгоритм» — покажу построение ' +
        'минимального остовного дерева по шагам: какое ребро берём, почему оно дешевле остальных ' +
        'и как растёт вес дерева.';
      list.innerHTML = '<div class="stepEmpty">Шаги появятся после запуска алгоритма.</div>';
      list.scrollTop = 0;
      playBtn.textContent = '▶ Запустить алгоритм';
      playBtn.disabled = !S.graph || !S.graph.nodes.length;
      // «Шаг» и «В конец» работают и до запуска: первый щелчок просто показывает первый шаг
      stepBtn.disabled = endBtn.disabled = !S.graph || !S.graph.nodes.length;
      backBtn.disabled = resetBtn.disabled = true;
      byId('mLegend').hidden = true;
      renderStateRows(null);
      renderTreeTable(byId('mTreeTable'), null);
      return;
    }

    const last = s.steps.length - 1;
    const step = s.steps[s.idx];
    stashSession(); // запоминаем позицию: смена старта/алгоритма/графа её не потеряет
    counter.textContent = 'шаг ' + (s.idx + 1) + ' / ' + s.steps.length;
    bar.style.width = (s.idx / last * 100).toFixed(1) + '%';
    desc.className = 'descBox';
    desc.textContent = step.text;
    byId('mLegend').hidden = false;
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
      item.addEventListener('click', () => {
        setPlaying(false);
        s.idx = i;
        renderSessionUI(); renderCanvas(); renderMatrices();
      });
      list.appendChild(item);
    });
    void list.querySelector('.stepItem.current');
    // К последнему шагу список прокручивает кнопка «Вниз» рядом с заголовком.

    renderStateRows(step);
    renderTreeTable(byId('mTreeTable'), step);
  }

  function scrollStepListToBottom() {
    const list = byId('mStepList');
    list.scrollTo({ top: list.scrollHeight, behavior: 'smooth' });
  }

  function chipRow(container, values, render) {
    container.innerHTML = '';
    if (!values.length) {
      const sp = document.createElement('span');
      sp.className = 'none';
      sp.textContent = '—';
      container.appendChild(sp);
      return;
    }
    values.forEach((v, i) => {
      const c = document.createElement('span');
      c.className = 'chip';
      render(c, v, i);
      container.appendChild(c);
    });
  }

  function renderStateRows(step) {
    if (!step) {
      chipRow(byId('mStateInTree'), [], () => {});
      chipRow(byId('mStateTreeEdges'), [], () => {});
      chipRow(byId('mStateCands'), [], () => {});
      chipRow(byId('mStateRejected'), [], () => {});
      byId('mStateTotal').textContent = '0';
      return;
    }
    chipRow(byId('mStateInTree'), step.inTree, (c, id) => { c.textContent = nodeName(id); });
    chipRow(byId('mStateTreeEdges'), step.treeEdges, (c, id) => {
      const e = edgeById(id);
      c.textContent = e ? edgeLabel(e) : '?';
    });
    chipRow(byId('mStateCands'), step.candidates, (c, id) => {
      const e = edgeById(id);
      if (!e) { c.textContent = '?'; return; }
      c.textContent = edgeLabel(e);
      c.style.borderColor = 'var(--amber)';
      c.style.color = 'var(--accent-ink)';
    });
    chipRow(byId('mStateRejected'), step.rejected, (c, id) => {
      const e = edgeById(id);
      if (!e) { c.textContent = '?'; return; }
      c.textContent = edgeLabel(e);
      c.style.borderColor = 'var(--bad)';
      c.style.color = 'var(--bad)';
    });
    byId('mStateTotal').textContent = step.totalWeight +
      (step.phase > 1 ? ' · деревьев: ' + step.phase : '');
  }

  /* ---------- Левая панель: пресеты, файлы, матрица ---------- */

  async function populatePresets() {
    const sel = byId('mPresetSelect');
    sel.innerHTML = '';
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
      o.textContent = 'Список недоступен';
      o.value = '';
      sel.appendChild(o);
    }
  }

  async function loadPreset(fileName, silent) {
    try {
      const view = await App.api('/api/graphs/preset', { fileName });
      if (S.graph) GraphUndo.pushStr(JSON.stringify(S.graph));
      S.graph = view.graph;
      S.adj = view.adj;
      S.inc = view.inc;
      S.sel = null;
      S.presetChoice = fileName;
      byId('mPresetSelect').value = fileName;
      byId('mMatrixType').value = view.type === 'inc' ? 'inc' : 'adj';
      resetSession(); // шаги старого графа больше не имеют смысла
      updateMatrixHints();
      updateGridToolbar();
      App.hideMatrixErrors();
      renderAll();
      syncGridFromGraph();
      saveState();
      if (!silent) App.toast(view.message);
    } catch (err) {
      App.toast(err.message, true);
    }
  }

  function updateMatrixHints() {
    const type = byId('mMatrixType').value;
    const hint = byId('mMatrixFormatHint');
    if (type === 'adj') {
      hint.textContent = 'Клетка на пересечении строки и столбца — вес ребра; 0 или пусто — ребра нет. ' +
        'Симметричная таблица — неориентированный граф, несимметричная — ориентированный.';
    } else {
      hint.textContent = 'Строки — вершины, столбцы — рёбра. Неориентированный граф: в столбце две «1»; ' +
        'ориентированный: «1» — исток и «−1» — сток. Веса инцидентность не передаёт — рёбра получат вес 1.';
    }
  }

  async function handleLoadedFile(fname, text) {
    try {
      const view = await App.api('/api/graphs/import', { fileName: fname, text });
      S.sel = null;
      byId('mMatrixType').value = view.type === 'inc' ? 'inc' : 'adj';
      updateMatrixHints();
      updateGridToolbar();
      App.hideMatrixErrors();
      applyView(view); // applyView сам синхронизирует сетку
      matchPresetForView(view);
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
    updateGridToolbar();
    wireGrid();

    // Отдельное окно «Развернуть» (закрытие — общий обработчик в app.js)
    byId('mGridExpand').addEventListener('click', () => App.Modal.open('Матрица: редактор', byId('mGridHost')));
    byId('mAdjExpand').addEventListener('click', () => App.Modal.open('Матрица смежности графа', byId('mAdjTable')));
    byId('mTreeExpand').addEventListener('click', () => App.Modal.open('Рёбра остовного дерева', byId('mTreeTable')));

    // Режимы
    document.querySelectorAll('#mModeSwitch .seg').forEach(b => b.addEventListener('click', () => setMode(b.dataset.mode)));

    // Отмена действий с графом и зум полотна
    byId('mUndoBtn').addEventListener('click', undoGraph);
    byId('mZoomInBtn').addEventListener('click', () => zoomAt(500, 310, 1.25));
    byId('mZoomOutBtn').addEventListener('click', () => zoomAt(500, 310, 1 / 1.25));
    byId('mZoomResetBtn').addEventListener('click', resetView);
    applyViewTransform();

    // Панель свойств
    byId('mSelDeleteBtn').addEventListener('click', () => deleteSelected('only'));
    byId('mSelCascadeBtn').addEventListener('click', () => deleteSelected('cascade'));
    byId('mSelName').addEventListener('keydown', ev => { if (ev.key === 'Enter') ev.target.blur(); });
    byId('mSelName').addEventListener('blur', async () => {
      if (!S.sel || S.sel.type !== 'node' || !S.graph) return;
      const n = nodeById(S.sel.id);
      if (!n) return;
      const nm = byId('mSelName').value.trim();
      if (nm === n.name) return;
      try {
        const view = await editReq({ graph: S.graph, op: 'renameNode', id: n.id, name: nm });
        applyView(view);
      } catch (err) {
        App.toast(err.message, true);
        byId('mSelName').value = n.name;
      }
    });
    byId('mSelWeight').addEventListener('keydown', ev => { if (ev.key === 'Enter') ev.target.blur(); });
    byId('mSelWeight').addEventListener('blur', async () => {
      if (!S.sel || S.sel.type !== 'edge' || !S.graph) return;
      const e = edgeById(S.sel.id);
      if (!e) return;
      const v = parseInt(byId('mSelWeight').value, 10);
      if (!Number.isInteger(v) || v < 1 || v > 999) {
        App.toast('Вес ребра — целое число от 1 до 999 (0 в матрице смежности значит «ребра нет»).', true);
        byId('mSelWeight').value = e.w;
        return;
      }
      if (v === e.w) return;
      try {
        const view = await editReq({ graph: S.graph, op: 'setWeight', id: e.id, w: v });
        applyView(view);
      } catch (err) {
        App.toast(err.message, true);
        byId('mSelWeight').value = e.w;
      }
    });

    // Канвас
    wireCanvas();

    // Пресеты
    byId('mPresetSelect').addEventListener('change', ev => { if (ev.target.value) loadPreset(ev.target.value); });

    // Матрица
    byId('mMatrixType').addEventListener('change', async () => {
      const newType = byId('mMatrixType').value;
      const oldType = newType === 'adj' ? 'inc' : 'adj';
      updateMatrixHints();
      updateGridToolbar();
      if (gridKeyWithType(oldType) === graphMatrixKey(oldType)) {
        // Сетку не редактировали — просто показать матрицу графа в новом типе.
        syncGridFromGraph(snapshotWith(oldType));
        return;
      }
      // Сетку редактировали: применить её как новый тип — если ошибок нет.
      GridHistory.push(snapshotWith(oldType));
      await applyGridMatrix({ quiet: true });
    });
    byId('mApplyMatrixBtn').addEventListener('click', () => applyGridMatrix());
    byId('mUndoMatrixBtn').addEventListener('click', undoGrid);

    // Файлы
    byId('mSaveJsonBtn').addEventListener('click', async () => {
      if (!S.graph.nodes.length) { App.toast('Граф пуст — сохранять нечего', true); return; }
      try {
        const res = await App.api('/api/graphs/export', { graph: S.graph, format: 'json' });
        App.downloadFile(res.fileName, res.content, res.mime, false);
        App.toast('Граф сохранён в ' + res.fileName);
      } catch (err) { App.toast(err.message, true); }
    });
    byId('mSaveAdjCsvBtn').addEventListener('click', async () => {
      if (!S.graph.nodes.length) { App.toast('Граф пуст — сохранять нечего', true); return; }
      try {
        const res = await App.api('/api/graphs/export', { graph: S.graph, format: 'adj' });
        App.downloadFile(res.fileName, res.content, res.mime, true);
        App.toast('Матрица смежности сохранена в ' + res.fileName);
      } catch (err) { App.toast(err.message, true); }
    });
    byId('mSaveTreeJsonBtn').addEventListener('click', async () => {
      if (!S.graph.nodes.length) { App.toast('Граф пуст — сохранять нечего', true); return; }
      try {
        const res = await App.api('/api/mst/export-tree', { graph: S.graph, algo: S.algo, startId: currentStartId(), format: 'json' });
        App.downloadFile(res.fileName, res.content, res.mime, false);
        App.toast('Остовное дерево сохранено в ' + res.fileName);
      } catch (err) { App.toast(err.message, true); }
    });
    byId('mSaveTreeCsvBtn').addEventListener('click', async () => {
      if (!S.graph.nodes.length) { App.toast('Граф пуст — сохранять нечего', true); return; }
      try {
        const res = await App.api('/api/mst/export-tree', { graph: S.graph, algo: S.algo, startId: currentStartId(), format: 'csv' });
        App.downloadFile(res.fileName, res.content, res.mime, true);
        App.toast('Матрица смежности дерева сохранена в ' + res.fileName);
      } catch (err) { App.toast(err.message, true); }
    });
    byId('mLoadFileBtn').addEventListener('click', () => byId('mFileInput').click());
    byId('mFileInput').addEventListener('change', ev => {
      const f = ev.target.files && ev.target.files[0];
      if (!f) return;
      const reader = new FileReader();
      reader.onload = () => { handleLoadedFile(f.name, String(reader.result)); ev.target.value = ''; };
      reader.onerror = () => { App.toast('Не удалось прочитать файл', true); };
      reader.readAsText(f);
    });

    // Очистка
    byId('mClearBtn').addEventListener('click', async () => {
      if (S.graph.nodes.length && !window.confirm('Удалить все вершины и рёбра?')) return;
      S.sel = null;
      try {
        const view = await editReq({ graph: S.graph, op: 'clear' });
        applyView(view);
        matchPresetForView(view);
      } catch (err) { App.toast(err.message, true); }
    });

    // Алгоритм и стартовая вершина
    byId('mAlgoPrim').addEventListener('click', () => setAlgo('prim'));
    byId('mAlgoKruskal').addEventListener('click', () => setAlgo('kruskal'));
    byId('mStartSelect').addEventListener('change', () => {
      if (S.session) { resetSession(); ensureSession(); }
      updateSelBar();       // пересчитать подсказку «с потомками» от новой стартовой вершины
      renderAll();
    });

    // Воспроизведение
    byId('mPlayBtn').addEventListener('click', async () => {
      const s = await ensureSession();
      if (!s) return;
      if (s.playing) { setPlaying(false); }
      else {
        if (s.idx >= s.steps.length - 1) s.idx = 0;
        setPlaying(true);
        renderSessionUI(); renderCanvas(); renderMatrices();
      }
    });
    byId('mStepBtn').addEventListener('click', async () => {
      const fresh = !S.session;
      const s = await ensureSession();
      if (!s) return;
      setPlaying(false);
      if (!fresh && s.idx < s.steps.length - 1) s.idx++;
      renderSessionUI(); renderCanvas(); renderMatrices();
    });
    byId('mEndBtn').addEventListener('click', async () => {
      const s = await ensureSession();
      if (!s) return;
      setPlaying(false);
      s.idx = s.steps.length - 1;
      renderSessionUI(); renderCanvas(); renderMatrices();
      scrollStepListToBottom();
    });
    byId('mBackBtn').addEventListener('click', () => {
      const s = S.session;
      if (!s) return;
      setPlaying(false);
      if (s.idx > 0) { s.idx--; renderSessionUI(); renderCanvas(); renderMatrices(); }
    });
    byId('mResetBtn').addEventListener('click', () => {
      S.sessionCache.delete(sessionKey()); // «Сброс» — начать алгоритм с первого шага
      resetSession();
      renderAll();
    });
    byId('mStepDownBtn').addEventListener('click', scrollStepListToBottom);
    byId('mDelayRange').addEventListener('input', ev => { S.delay = parseInt(ev.target.value, 10); byId('mDelayVal').textContent = S.delay; });

    // Стартовый граф: из черновика браузера или первый пресет
    await populatePresets();
    const draft = restoreState();
    if (draft) {
      try {
        const view = await App.api('/api/graph/view', { graph: draft });
        S.graph = view.graph;
        S.adj = view.adj;
        S.inc = view.inc;
        renderAll();
        syncGridFromGraph();
        return;
      } catch (e) { /* черновик повреждён — загрузим пресет */ }
    }
    if (S.presets.length) await loadPreset(S.presets[0].fileName, true);
    renderAll();
  }

  function setAlgo(algo) {
    S.algo = algo;
    byId('mAlgoPrim').classList.toggle('active', algo === 'prim');
    byId('mAlgoKruskal').classList.toggle('active', algo === 'kruskal');
    if (S.session) { resetSession(); ensureSession(); }
    renderAll();
  }

  return { init };

})();

