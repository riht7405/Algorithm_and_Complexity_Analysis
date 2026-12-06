'use strict';
/* ============================================================
   Лабораторная работа №5 · Вкладка «Задание 2»: транспортная
   сеть и максимальный поток. Вычисления (проверки ввода, поиск
   максимального потока Эдмондса–Карпа, сохранение файлов) делаются
   на сервере через API; здесь — отрисовка канваса, таблиц и
   воспроизведение шагов алгоритма.
   ============================================================ */

const FlowTab = (() => {

  const S = {
    net: null,            // состояние сети с сервера: {graph:{directed,nodes,edges,seqNode,seqEdge}, sourceId, sinkId}
    adj: null,            // матрица пропускных способностей (DTO с сервера)
    sel: null,            // {type:'node'|'edge', id} | null
    mode: 'select',       // select | addNode | addEdge
    pendingFrom: null,    // узел-исток ребра в режиме «+ Ребро»
    mouse: { x: 500, y: 300 },
    session: null,        // {steps, idx, playing, timer}
    sessionCache: new Map(), // ключ (сеть+исток+сток) -> {steps, idx} — шаги переживают смену истока/стока
    delay: 400,
    drag: null,           // активное перетаскивание узла
    pan: null,            // активное перетаскивание полотна (пан)
    view: { k: 1, tx: 0, ty: 0 }, // масштаб и сдвиг полотна
    presetChoice: '',     // выбранный пресет в списке
    presetSigs: {},       // fileName -> сигнатура матрицы пресета (для «Пользовательская»)
    presets: []           // список пресетов с сервера
  };

  const STORE_KEY = 'lab5.network.v2';

  function byId(id) { return document.getElementById(id); }
  function SVG_NS() { return 'http://www.w3.org/2000/svg'; }
  function svgEl(tag, attrs) {
    const e = document.createElementNS(SVG_NS(), tag);
    for (const k in attrs) e.setAttribute(k, attrs[k]);
    return e;
  }

  /* ---------- Поиск в текущем состоянии сети ---------- */

  function graph() { return S.net.graph; }
  function nodeById(id) { return graph().nodes.find(n => n.id === id) || null; }
  function edgeById(id) { return graph().edges.find(e => e.id === id) || null; }
  function nodeIndex(id) { return graph().nodes.findIndex(n => n.id === id); }
  function nodeName(id) { const n = nodeById(id); return n ? n.name : '?'; }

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
    // Последовательное выполнение: каждая операция получает актуальное состояние сети.
    const run = editChain.then(() => App.api('/api/network/edit', payload));
    editChain = run.then(() => undefined, () => undefined);
    return run;
  }

  function applyView(view, opts) {
    opts = opts || {};
    // Каждая смена сети запоминается: «Отменить» возвращает предыдущее состояние целиком.
    // Сама отмена в историю не пишется — иначе повторные нажатия «Отменить» шагают туда-обратно.
    if (S.net && !opts.noUndoPush) Undo.pushStr(JSON.stringify(S.net));
    S.net = view.network;
    S.adj = view.adj;
    if (S.sel) {
      const ok = S.sel.type === 'node' ? nodeById(S.sel.id) : edgeById(S.sel.id);
      if (!ok) S.sel = null;
    }
    resetSession();
    saveState();
    renderAll();
    syncGridFromGraph();
    if (!opts.silent && view.message) App.toast(view.message);
    updateSelBar();
  }

  function resetSession() {
    if (S.session && S.session.timer) clearTimeout(S.session.timer);
    S.session = null;
  }

  /* ---------- Отмена действий с сетью (кнопка в тулбаре канваса) ---------- */

  const Undo = {
    stack: [],
    sync() { const b = byId('nUndoBtn'); if (b) b.disabled = this.stack.length === 0; },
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

  async function undoNetwork() {
    const net = Undo.pop();
    if (!net) return;
    try {
      const view = await App.api('/api/network/view', { network: net });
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
    sync() { byId('nUndoMatrixBtn').disabled = this.stack.length === 0; },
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
      rowLabels: Grid.rowLabels.slice(),
      colLabels: Grid.colLabels.slice(),
      cells: Grid.cells.map(r => r.slice())
    };
  }

  function gridContentKey() {
    return JSON.stringify([Grid.rowLabels, Grid.colLabels, Grid.cells]);
  }

  /** Ключ матрицы текущей сети — для сравнения «грязная ли сетка». */
  function graphMatrixKey() {
    const m = S.adj;
    return JSON.stringify([m.rows, m.cols, m.data.map(row => row.map(String))]);
  }

  /** Синхронизировать сетку с текущей сетью. Предыдущее состояние попадает в историю «Отменить». */
  function syncGridFromGraph(pushState) {
    const m = S.adj;
    const next = {
      rowLabels: m.rows.slice(),
      colLabels: m.cols.slice(),
      cells: m.data.map(row => row.map(String))
    };
    const before = pushState || gridSnapshot();
    const changed = gridContentKey() !== JSON.stringify([next.rowLabels, next.colLabels, next.cells]);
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
    Grid.rowLabels.push(name);
    Grid.colLabels.push(name);
    Grid.cells.forEach(row => row.push('0'));
    Grid.cells.push(Grid.colLabels.map(() => '0'));
    renderGrid();
  }

  function gridDelVertex() {
    if (!Grid.rowLabels.length) return;
    GridHistory.push(gridSnapshot());
    Grid.rowLabels.pop();
    Grid.colLabels.pop();
    Grid.cells.pop();
    Grid.cells.forEach(row => row.pop());
    renderGrid();
  }

  function renderGrid() {
    const host = byId('nGridHost');
    const nR = Grid.rowLabels.length, nC = Grid.colLabels.length;
    host.innerHTML = '';
    if (nR === 0 && nC === 0) {
      const p = document.createElement('p');
      p.className = 'gridEmpty';
      p.textContent = 'Пусто — добавьте узел кнопкой «＋ Узел»';
      host.appendChild(p);
      return;
    }
    const table = document.createElement('table');
    table.className = 'gridEdit';
    table.id = 'nGridTable';
    const headRow = table.createTHead().insertRow();
    const corner = document.createElement('th');
    corner.className = 'corner';
    corner.textContent = 'из \\ в';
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
        if (r === c) {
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
    // Каждое изменение сетки — отдельный шаг «Отменить»: снимок берём при входе в ячейку.
    byId('nGridHost').addEventListener('focusin', ev => {
      const t = ev.target;
      if (t.classList && (t.classList.contains('cellNum') || t.classList.contains('cellLbl'))) {
        GridHistory.push(gridSnapshot());
      }
    });
    byId('nGridHost').addEventListener('input', ev => {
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
    byId('nGridAddVertex').addEventListener('click', gridAddVertex);
    byId('nGridDelVertex').addEventListener('click', gridDelVertex);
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

  /** Применить матрицу из сетки. */
  async function applyGridMatrix(opts) {
    opts = opts || {};
    const text = gridToText();
    try {
      const view = await App.api('/api/networks/apply', { text });
      S.sel = null;
      App.hideMatrixErrors();
      applyView(view, { silent: true });
      matchPresetForView(view);
      if (!opts.quiet && view.message) App.toast(view.message);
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
    const sel = byId('nPresetSelect');
    let userOpt = sel.querySelector('option[value="__user"]');
    if (!userOpt) {
      userOpt = document.createElement('option');
      userOpt.value = '__user';
      userOpt.hidden = true;
      userOpt.textContent = 'Пользовательская';
      sel.appendChild(userOpt);
    }
    const sig = view.matrixText;
    try {
      const need = S.presets.filter(p => S.presetSigs[p.fileName] === undefined);
      await Promise.all(need.map(p =>
        App.api('/api/networks/preset', { fileName: p.fileName })
          .then(v => { S.presetSigs[p.fileName] = v.matrixText; })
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
    while (st && JSON.stringify([st.rowLabels, st.colLabels, st.cells]) === gridContentKey()) {
      st = GridHistory.pop();
    }
    if (!st) { GridHistory.sync(); return; }
    Grid.rowLabels = st.rowLabels.slice();
    Grid.colLabels = st.colLabels.slice();
    Grid.cells = st.cells.map(r => r.slice());
    renderGrid();
    App.hideMatrixErrors();
  }

  /* ---------- Черновик в браузере ---------- */

  function saveState() {
    try { localStorage.setItem(STORE_KEY, JSON.stringify(S.net)); } catch (e) { /* приватный режим — просто пропускаем */ }
  }
  function restoreState() {
    try {
      const raw = localStorage.getItem(STORE_KEY);
      if (!raw) return null;
      const net = JSON.parse(raw);
      return net && net.graph && Array.isArray(net.graph.nodes) && Array.isArray(net.graph.edges) ? net : null;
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
    // Встречные дуги (A→B и B→A) рисуются дугами, чтобы не накладывались.
    const anti = graph().edges.some(x => x.from === e.to && x.to === e.from);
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
    const svg = byId('nCanvas');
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
    byId('nWorld').setAttribute('transform', 'translate(' + v.tx + ' ' + v.ty + ') scale(' + v.k + ')');
  }

  function clampView() {
    const v = S.view;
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
    try { byId('nCanvas').setPointerCapture(ev.pointerId); } catch (e) { /* синтетические события — захват не нужен */ }
    byId('nCanvas').classList.add('panning');
  }

  function endPan() {
    S.pan = null;
    byId('nCanvas').classList.remove('panning');
  }

  /* ---------- Отрисовка канваса ---------- */

  function currentStep() {
    return S.session && S.session.steps[S.session.idx] ? S.session.steps[S.session.idx] : null;
  }

  function renderCanvas() {
    const g = graph();
    const gE = byId('nGEdges'), gN = byId('nGNodes'), gP = byId('nGPreview');
    gE.innerHTML = ''; gN.innerHTML = ''; gP.innerHTML = '';
    byId('nEmptyHint').setAttribute('visibility', g.nodes.length ? 'hidden' : 'visible');

    const step = currentStep();
    const flows = new Map(step ? step.flows.map(f => [f.edgeId, f.flow]) : []);
    const pathSet = new Set(step ? step.path.map(h => h.edgeId) : []);
    const cutSet = new Set(step ? step.cutEdges : []);
    const visitedSet = new Set(step ? step.visited : []);
    const agendaSet = new Set(step ? step.agenda : []);

    // Рёбра
    for (const e of g.edges) {
      const geo = edgeGeometry(e);
      if (!geo) continue;
      const flow = flows.get(e.id) || 0;
      const onPath = pathSet.has(e.id);
      const isCut = cutSet.has(e.id);
      const isActive = !!(step && step.activeEdgeId === e.id);
      const cls = ['svgEdge'];
      if (S.sel && S.sel.type === 'edge' && S.sel.id === e.id) cls.push('sel');
      if (onPath) cls.push('tree');
      if (isCut) cls.push('cut');
      if (isActive) cls.push(step.edgeKind === 'skip' ? 'rejected' : 'active');
      const grp = svgEl('g', { class: cls.join(' ') });

      const line = svgEl('path', { class: 'line', d: geo.d });
      const arrowColor = isActive && step.edgeKind === 'skip' ? 'red'
        : (isCut ? 'amber' : (onPath || isActive ? 'teal' : 'gray'));
      line.setAttribute('marker-end', 'url(#n-arrow-' + arrowColor + ')');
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

      // Метка ребра: «поток / пропускная способность»
      const lbl = svgEl('g', {
        class: 'svgEdgeLabel' + (onPath ? ' tree' : '') + (isCut ? ' cut' : '') +
               (isActive ? ' ' + (step.edgeKind === 'skip' ? 'rejected' : 'active') : '') +
               (!isActive && !onPath && !isCut && flow >= e.w ? ' sat' : '')
      });
      const txt = flow + '/' + e.w;
      const w = txt.length * 7 + 12;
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

    // Узлы
    for (const n of g.nodes) {
      const r = nodeRadiusOf(n);
      const cls = ['svgNode'];
      if (n.id === S.net.sourceId) cls.push('source');
      if (n.id === S.net.sinkId) cls.push('sink');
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

      // Значки истока и стока
      if (n.id === S.net.sourceId) {
        const bx = n.x - (r - 2) * 0.72, by = n.y - (r - 2) * 0.72;
        grp.appendChild(svgEl('circle', { class: 'badge srcBadge', cx: bx, cy: by, r: 9 }));
        const bt = svgEl('text', { class: 'badgeTxt', x: bx, y: by + 0.5 });
        bt.textContent = 'S';
        grp.appendChild(bt);
      }
      if (n.id === S.net.sinkId) {
        const bx = n.x + (r - 2) * 0.72, by = n.y - (r - 2) * 0.72;
        grp.appendChild(svgEl('circle', { class: 'badge sinkBadge', cx: bx, cy: by, r: 9 }));
        const bt = svgEl('text', { class: 'badgeTxt', x: bx, y: by + 0.5 });
        bt.textContent = 'T';
        grp.appendChild(bt);
      }

      grp.style.cursor = S.mode === 'select' ? 'move' : 'pointer';
      // Слушатели на всей группе узла: значки истока/стока и имя ведут себя как
      // часть узла — по ним узел тоже двигается и выделяется, текст не выделяется.
      grp.addEventListener('pointerdown', ev => onNodePointerDown(ev, n.id));
      grp.addEventListener('dblclick', () => onNodeDblClick(n.id));
      gN.appendChild(grp);
    }
  }

  /* ---------- Взаимодействие с канвасом ---------- */

  function onNodePointerDown(ev, id) {
    if (!S.net) return;
    ev.stopPropagation();
    if (S.mode === 'addEdge') {
      if (S.pendingFrom === null) {
        S.pendingFrom = id;
        App.toast('Узел-исток ребра: ' + nodeName(id) + ' — теперь щёлкни по узлу-приёмнику');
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
    if (S.mode === 'addNode') return; // щелчки по узлам в этом режиме игнорируются
    // Режим «Выбор»: перетаскивание (координаты правит клиент, серверу они уезжают со следующей операцией)
    const n = nodeById(id);
    const p = worldFromEvent(ev);
    S.drag = { id, offX: p.x - n.x, offY: p.y - n.y, moved: false, sx: p.x, sy: p.y };
    try { byId('nCanvas').setPointerCapture(ev.pointerId); } catch (e) { /* синтетические события — захват не нужен */ }
  }

  async function addEdgeBetween(fromId, toId) {
    S.pendingFrom = null;
    try {
      const view = await editReq({ network: S.net, op: 'addEdge', fromId, toId });
      const newEdge = view.network.graph.edges[view.network.graph.edges.length - 1];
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
    byId('nSelName').focus();
    byId('nSelName').select();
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
      const view = await editReq({ network: S.net, op: 'addNode', x: p.x, y: p.y });
      const newNode = view.network.graph.nodes[view.network.graph.nodes.length - 1];
      S.sel = { type: 'node', id: newNode.id };
      applyView(view);
    } catch (err) { App.toast(err.message, true); }
  }

  function wireCanvas() {
    const svg = byId('nCanvas');
    svg.addEventListener('pointerdown', ev => {
      if (ev.button === 1) {
        // Средняя кнопка мыши — пан из любого места поля.
        ev.preventDefault();
        startPan(ev);
        return;
      }
      const onBg = ev.target === svg || ev.target.tagName.toLowerCase() === 'rect' || ev.target.id === 'nEmptyHint';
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
      if (!S.net) return;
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
          // Перенос узла не выделяет его: выделение ставится только кликом.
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
      if (!S.net) return;
      if (ev.target === svg || ev.target.tagName.toLowerCase() === 'rect' || ev.target.id === 'nEmptyHint') {
        if (S.mode === 'select') addNodeAt(worldFromEvent(ev));
      }
    });
  }

  document.addEventListener('keydown', ev => {
    const tag = (document.activeElement && document.activeElement.tagName) || '';
    if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT') return;
    // Горячие клавиши работают, когда активна вкладка задания 2.
    if (!document.getElementById('tab-task2').classList.contains('active')) return;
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
    document.querySelectorAll('#nModeSwitch .seg').forEach(b => b.classList.toggle('active', b.dataset.mode === mode));
    const hints = {
      select: 'Перетаскивай узлы мышью, <b>двойной щелчок</b> по полю — новый узел',
      addNode: 'Щёлкни по свободному месту — там появится узел',
      addEdge: 'Щёлкни по узлу-истоку ребра, затем по узлу-приёмнику (<b>Esc</b> — отмена)'
    };
    byId('nModeHint').innerHTML = hints[mode] || '';
    renderCanvas();
  }

  /* ---------- Панель свойств выбранного ---------- */

  let previewSeq = 0;

  async function updateCascadePreview() {
    const sel = S.sel;
    if (!sel) return;
    const seq = ++previewSeq;
    try {
      const res = await App.api('/api/network/cascade-preview', {
        network: S.net, kind: sel.type, id: sel.id
      });
      // Ответ мог устареть: выбор сменился, пока запрос летел.
      if (seq !== previewSeq || !S.sel || S.sel.id !== sel.id || S.sel.type !== sel.type) return;
      const doomed = res.names || [];
      byId('nSelCascadeBtn').textContent = doomed.length
        ? 'Удалить с потомками (' + doomed.length + ')'
        : 'Удалить с потомками';
      byId('nSelCascadeBtn').hidden = false;
      byId('nSelHint').textContent = sel.type === 'node'
        ? (doomed.length
          ? '«С потомками»: вместе с ' + nodeName(sel.id) + ' исчезнут узлы, которые держатся только на нём (недостижимы от истока без него): ' + doomed.join(', ') + '.'
          : '«С потомками»: потомков нет — удалится только сам узел (с его рёбрами).')
        : (doomed.length
          ? '«С потомками»: после удаления ребра потеряют связь с истоком и исчезнут: ' + doomed.join(', ') + '.'
          : '«С потомками»: «висящей» части нет — удалится только само ребро.');
    } catch (e) { /* оценки нет — кнопка просто без счётчика */ }
  }

  function updateSelBar() {
    const bar = byId('nSelBar');
    if (!S.sel || !S.net) { bar.hidden = true; return; }
    if (S.sel.type === 'node') {
      const n = nodeById(S.sel.id);
      if (!n) { S.sel = null; bar.hidden = true; return; }
      bar.hidden = false;
      const role = n.id === S.net.sourceId ? ' (исток)' : (n.id === S.net.sinkId ? ' (сток)' : '');
      byId('nSelTitle').textContent = 'Выбран узел ' + n.name + role;
      byId('nSelNameField').hidden = false;
      byId('nSelName').value = n.name;
      byId('nSelCapField').hidden = true;
      byId('nSelFlipBtn').hidden = true;
      byId('nSelDeleteBtn').textContent = 'Удалить только узел';
      byId('nSelCascadeBtn').textContent = 'Удалить с потомками';
      byId('nSelCascadeBtn').hidden = false;
      byId('nSelHint').textContent = 'Оцениваю «висящую» часть…';
    } else {
      const e = edgeById(S.sel.id);
      if (!e) { S.sel = null; bar.hidden = true; return; }
      bar.hidden = false;
      byId('nSelTitle').textContent = 'Выбрано ребро ' + nodeName(e.from) + ' → ' + nodeName(e.to) + ' (пропускная способность ' + e.w + ')';
      byId('nSelNameField').hidden = true;
      byId('nSelCapField').hidden = false;
      byId('nSelCap').value = e.w;
      byId('nSelFlipBtn').hidden = false;
      byId('nSelDeleteBtn').textContent = 'Удалить только ребро';
      byId('nSelCascadeBtn').textContent = 'Удалить с потомками';
      byId('nSelCascadeBtn').hidden = false;
      byId('nSelHint').textContent = 'Оцениваю «висящую» часть…';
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
      const view = await editReq({ network: S.net, op, id: sel.id });
      S.sel = null;
      applyView(view);
    } catch (err) { App.toast(err.message, true); }
  }

  /* ---------- Таблицы: матрица и потоки ---------- */

  function renderMatrices() {
    const adjWrap = byId('nAdjTable');
    adjWrap.innerHTML = '';

    if (!graph().nodes.length) {
      adjWrap.innerHTML = '<p class="mHint" style="padding:10px">Сеть пуста — матрица появится, когда будут узлы.</p>';
      renderFlowTable(null);
      return;
    }

    const selIdx = S.sel && S.sel.type === 'node' ? nodeIndex(S.sel.id) : -1;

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
  }

  /** Таблица «Потоки по рёбрам»: поток / пропускная способность и состояние каждого ребра. */
  function renderFlowTable(step) {
    const wrap = byId('nFlowTable');
    wrap.innerHTML = '';
    const g = graph();
    if (!g.edges.length) {
      wrap.innerHTML = '<p class="mHint" style="padding:10px">В сети нет рёбер.</p>';
      return;
    }
    const flows = new Map(step ? step.flows.map(f => [f.edgeId, f.flow]) : []);
    const pathSet = new Set(step ? step.path.map(h => h.edgeId) : []);
    const cutSet = new Set(step ? step.cutEdges : []);

    const t = document.createElement('table');
    t.className = 'matrix';
    const th = t.createTHead().insertRow();
    ['Ребро', 'Поток / пропускная', 'Состояние'].forEach(h => {
      const cell = document.createElement('th');
      cell.textContent = h;
      th.appendChild(cell);
    });
    const tb = t.createTBody();
    g.edges.forEach(e => {
      const flow = flows.get(e.id) || 0;
      const row = tb.insertRow();
      const td1 = row.insertCell();
      td1.textContent = nodeName(e.from) + ' → ' + nodeName(e.to);
      const td2 = row.insertCell();
      td2.textContent = flow + ' / ' + e.w;
      td2.className = 'wgt';
      const td3 = row.insertCell();
      if (flow === 0) td3.textContent = 'свободно';
      else if (flow >= e.w) { td3.textContent = 'насыщено'; td3.className = 'badCell'; }
      else td3.textContent = 'частично';
      if (pathSet.has(e.id)) row.classList.add('hl');
      if (cutSet.has(e.id)) row.classList.add('hlCut');
    });
    wrap.appendChild(t);
  }

  /* ---------- Исток, сток и алгоритм ---------- */

  function updateSourceSinkSelects() {
    const src = byId('nSrcSelect'), snk = byId('nSinkSelect');
    const prevSrc = parseInt(src.value, 10), prevSnk = parseInt(snk.value, 10);
    src.innerHTML = ''; snk.innerHTML = '';
    if (!graph().nodes.length) {
      for (const sel of [src, snk]) {
        const o = document.createElement('option');
        o.textContent = 'Сеть пуста';
        o.value = '';
        sel.appendChild(o);
        sel.disabled = true;
      }
      return;
    }
    src.disabled = snk.disabled = false;
    graph().nodes.forEach(n => {
      for (const sel of [src, snk]) {
        const o = document.createElement('option');
        o.value = n.id;
        o.textContent = n.name;
        sel.appendChild(o);
      }
    });
    src.value = nodeById(prevSrc) ? prevSrc : S.net.sourceId;
    snk.value = nodeById(prevSnk) ? prevSnk : S.net.sinkId;
    if (!nodeById(parseInt(src.value, 10))) src.value = graph().nodes[0].id;
    if (!nodeById(parseInt(snk.value, 10))) snk.value = graph().nodes[graph().nodes.length - 1].id;
  }

  async function setSource(id) {
    if (!S.net || id === S.net.sourceId) return;
    try {
      const view = await editReq({ network: S.net, op: 'setSource', id });
      applyView(view, { silent: true });
      // Вернуть шаги алгоритма: если такая сеть+исток+сток уже считались — та же позиция.
      if (graph().nodes.length) await ensureSession();
    } catch (err) {
      App.toast(err.message, true);
      byId('nSrcSelect').value = S.net.sourceId;
    }
  }

  async function setSink(id) {
    if (!S.net || id === S.net.sinkId) return;
    try {
      const view = await editReq({ network: S.net, op: 'setSink', id });
      applyView(view, { silent: true });
      if (graph().nodes.length) await ensureSession();
    } catch (err) {
      App.toast(err.message, true);
      byId('nSinkSelect').value = S.net.sinkId;
    }
  }

  /* ---------- Кэш сессий алгоритма: позиция шагов переживает смену истока/стока ---------- */

  function netSignature() {
    return JSON.stringify({
      n: graph().nodes.map(n => [n.id, n.name]),
      e: graph().edges.map(e => [e.id, e.from, e.to, e.w])
    });
  }

  function sessionKey() {
    return netSignature() + '|' + String(S.net.sourceId) + '|' + String(S.net.sinkId);
  }

  function stashSession() {
    if (!S.session) return;
    S.sessionCache.set(sessionKey(), { steps: S.session.steps, idx: S.session.idx });
    while (S.sessionCache.size > 12) S.sessionCache.delete(S.sessionCache.keys().next().value);
  }

  async function ensureSession() {
    if (S.session) return S.session;
    const key = sessionKey();
    const cached = S.sessionCache.get(key);
    if (cached) {
      // Сеть, исток и сток те же, что раньше, — возвращаем сохранённые шаги
      // вместе с положением, на котором пользователь остановился.
      S.session = {
        steps: cached.steps,
        idx: Math.max(0, Math.min(cached.idx, cached.steps.length - 1)),
        playing: false,
        timer: null
      };
      renderSessionUI();
      renderCanvas();
      renderFlowTable(currentStep());
      return S.session;
    }
    if (!graph().nodes.length) { App.toast('Сеть пуста — добавь узлы, затем запусти алгоритм', true); return null; }
    try {
      const res = await App.api('/api/network/flow', { network: S.net });
      S.session = { steps: res.steps, idx: 0, playing: false, timer: null };
      renderSessionUI();
      renderCanvas();
      renderFlowTable(currentStep());
      return S.session;
    } catch (err) { App.toast(err.message, true); return null; }
  }

  function setPlaying(on) {
    const s = S.session;
    if (!s) return;
    s.playing = on;
    if (s.timer) { clearTimeout(s.timer); s.timer = null; }
    byId('nPlayBtn').textContent = on ? '⏸ Пауза' : (s.idx >= s.steps.length - 1 ? '▶ Запустить заново' : '▶ Продолжить');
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
        renderFlowTable(currentStep());
        scheduleTick();
      } else {
        setPlaying(false);
      }
    }, S.delay);
  }

  function renderSessionUI() {
    const s = S.session;
    const counter = byId('nStepCounter');
    const bar = byId('nProgressBar');
    const desc = byId('nDescBox');
    const list = byId('nStepList');
    const playBtn = byId('nPlayBtn'), stepBtn = byId('nStepBtn'), endBtn = byId('nEndBtn'), backBtn = byId('nBackBtn'), resetBtn = byId('nResetBtn');
    byId('nDelayVal').textContent = S.delay;

    if (!s) {
      counter.textContent = 'шаг 0 / 0';
      bar.style.width = '0';
      desc.className = 'descBox muted';
      desc.textContent = 'Выбери исток и сток справа, затем нажми «Запустить алгоритм» — покажу поиск ' +
        'максимального потока по шагам: как BFS ищет путь в остаточной сети, где узкое место ' +
        'пути и как растёт общий поток.';
      list.innerHTML = '<div class="stepEmpty">Шаги появятся после запуска алгоритма.</div>';
      list.scrollTop = 0;
      playBtn.textContent = '▶ Запустить алгоритм';
      playBtn.disabled = !graph().nodes.length;
      // «Шаг» и «В конец» работают и до запуска: первый щелчок просто показывает первый шаг
      stepBtn.disabled = endBtn.disabled = !graph().nodes.length;
      backBtn.disabled = resetBtn.disabled = true;
      byId('nLegend').hidden = true;
      renderStateRows(null);
      renderFlowTable(null);
      return;
    }

    const last = s.steps.length - 1;
    const step = s.steps[s.idx];
    stashSession(); // запоминаем позицию: смена истока/стока её не потеряет
    counter.textContent = 'шаг ' + (s.idx + 1) + ' / ' + s.steps.length;
    bar.style.width = (s.idx / last * 100).toFixed(1) + '%';
    desc.className = 'descBox';
    desc.textContent = step.text;
    byId('nLegend').hidden = false;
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
        renderSessionUI();
        renderCanvas();
        renderFlowTable(currentStep());
      });
      list.appendChild(item);
    });

    renderStateRows(step);
    renderFlowTable(step);
  }

  function scrollStepListToBottom() {
    const list = byId('nStepList');
    list.scrollTo({ top: list.scrollHeight, behavior: 'smooth' });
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
      const c = document.createElement('span');
      c.className = 'chip';
      c.textContent = nodeName(id);
      if (i === headIndex) {
        c.style.borderColor = 'var(--accent)';
        c.style.color = 'var(--accent-ink)';
        c.title = 'голова очереди BFS';
      }
      container.appendChild(c);
    });
  }

  function renderStateRows(step) {
    const agenda = byId('nStateAgenda');
    const visited = byId('nStateVisited');
    const path = byId('nStatePath');
    const flow = byId('nStateFlow');

    if (!step) {
      chipRow(agenda, [], -1);
      chipRow(visited, [], -1);
      path.innerHTML = '<span class="none">—</span>';
      flow.innerHTML = '<span class="none">—</span>';
      return;
    }

    chipRow(agenda, step.agenda, step.agenda.length ? 0 : -1);
    chipRow(visited, step.visited, -1);

    // Путь: для каждого ребра — чип «из → в»; обратные остаточные рёбра выделены.
    path.innerHTML = '';
    if (!step.path.length) {
      path.innerHTML = '<span class="none">—</span>';
    } else {
      step.path.forEach(hop => {
        const e = edgeById(hop.edgeId);
        if (!e) return;
        const fromId = hop.forward ? e.from : e.to;
        const toId = hop.forward ? e.to : e.from;
        const c = document.createElement('span');
        c.className = 'chip';
        c.textContent = nodeName(fromId) + ' → ' + nodeName(toId);
        if (!hop.forward) {
          c.style.borderColor = '#f3b6b6';
          c.style.color = '#b91c1c';
          c.title = 'обратное остаточное ребро: поток по ' + nodeName(e.from) + '→' + nodeName(e.to) + ' будет уменьшен';
        }
        path.appendChild(c);
      });
    }

    // Общий поток и фаза.
    flow.innerHTML = '';
    const c1 = document.createElement('span');
    c1.className = 'chip flowChip';
    c1.textContent = 'поток: ' + step.flowValue;
    flow.appendChild(c1);
    if (step.phase > 0) {
      const c2 = document.createElement('span');
      c2.className = 'chip';
      c2.textContent = 'фаза ' + step.phase;
      flow.appendChild(c2);
    }
  }

  /* ---------- Левая панель: пресеты, файлы, матрица ---------- */

  async function populatePresets() {
    const sel = byId('nPresetSelect');
    sel.innerHTML = '';
    try {
      S.presets = await App.api('/api/networks');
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
      const view = await App.api('/api/networks/preset', { fileName });
      if (S.net) Undo.pushStr(JSON.stringify(S.net));
      S.net = view.network;
      S.adj = view.adj;
      S.sel = null;
      S.presetChoice = fileName;
      byId('nPresetSelect').value = fileName;
      resetSession(); // шаги старой сети больше не имеют смысла
      App.hideMatrixErrors();
      updateSourceSinkSelects();
      renderAll();
      syncGridFromGraph();
      saveState();
      if (!silent) App.toast(view.message);
    } catch (err) {
      App.toast(err.message, true);
    }
  }

  async function handleLoadedFile(fname, text) {
    try {
      const view = await App.api('/api/networks/import', { fileName: fname, text });
      S.sel = null;
      App.hideMatrixErrors();
      applyView(view); // applyView сам синхронизирует сетку
      matchPresetForView(view);
    } catch (err) {
      if (err.errors) {
        App.showMatrixErrors('Файл не распознан ни как сеть, ни как матрица пропускных способностей:', err.errors);
      } else {
        App.toast(err.message, true);
      }
    }
  }

  /* ---------- Общая перерисовка ---------- */

  function renderAll() {
    if (!S.net) return;
    renderCanvas();
    renderMatrices();
    updateSourceSinkSelects();
    renderSessionUI();
  }

  /* ---------- Инициализация ---------- */

  async function init() {
    wireGrid();

    // Отдельное окно «Развернуть» (закрытие — общий обработчик в app.js)
    byId('nGridExpand').addEventListener('click', () => App.Modal.open('Матрица пропускных способностей: редактор', byId('nGridHost')));
    byId('nAdjExpand').addEventListener('click', () => App.Modal.open('Матрица пропускных способностей сети', byId('nAdjTable')));
    byId('nFlowExpand').addEventListener('click', () => App.Modal.open('Потоки по рёбрам', byId('nFlowTable')));

    // Режимы
    document.querySelectorAll('#nModeSwitch .seg').forEach(b => b.addEventListener('click', () => setMode(b.dataset.mode)));

    // Отмена действий с сетью и зум полотна
    byId('nUndoBtn').addEventListener('click', undoNetwork);
    byId('nZoomInBtn').addEventListener('click', () => zoomAt(500, 310, 1.25));
    byId('nZoomOutBtn').addEventListener('click', () => zoomAt(500, 310, 1 / 1.25));
    byId('nZoomResetBtn').addEventListener('click', resetView);
    applyViewTransform();

    // Панель свойств
    byId('nSelDeleteBtn').addEventListener('click', () => deleteSelected('only'));
    byId('nSelCascadeBtn').addEventListener('click', () => deleteSelected('cascade'));
    byId('nSelName').addEventListener('keydown', ev => { if (ev.key === 'Enter') ev.target.blur(); });
    byId('nSelName').addEventListener('blur', async () => {
      if (!S.sel || S.sel.type !== 'node' || !S.net) return;
      const n = nodeById(S.sel.id);
      if (!n) return;
      const nm = byId('nSelName').value.trim();
      if (nm === n.name) return;
      try {
        const view = await editReq({ network: S.net, op: 'renameNode', id: n.id, name: nm });
        applyView(view);
      } catch (err) {
        App.toast(err.message, true);
        byId('nSelName').value = n.name;
      }
    });
    byId('nSelCap').addEventListener('keydown', ev => { if (ev.key === 'Enter') ev.target.blur(); });
    byId('nSelCap').addEventListener('blur', async () => {
      if (!S.sel || S.sel.type !== 'edge' || !S.net) return;
      const e = edgeById(S.sel.id);
      if (!e) return;
      const v = parseInt(byId('nSelCap').value, 10);
      if (!Number.isInteger(v) || v < 1 || v > 999) {
        App.toast('Пропускная способность — целое число от 1 до 999 (0 в матрице значит «ребра нет»).', true);
        byId('nSelCap').value = e.w;
        return;
      }
      if (v === e.w) return;
      try {
        const view = await editReq({ network: S.net, op: 'setCapacity', id: e.id, w: v });
        applyView(view);
      } catch (err) {
        App.toast(err.message, true);
        byId('nSelCap').value = e.w;
      }
    });
    byId('nSelFlipBtn').addEventListener('click', async () => {
      if (!S.sel || S.sel.type !== 'edge' || !S.net) return;
      try {
        const view = await editReq({ network: S.net, op: 'flipEdge', id: S.sel.id });
        applyView(view, { silent: true });
      } catch (err) { App.toast(err.message, true); }
    });

    // Канвас
    wireCanvas();

    // Пресеты
    byId('nPresetSelect').addEventListener('change', ev => { if (ev.target.value) loadPreset(ev.target.value); });

    // Матрица
    byId('nApplyMatrixBtn').addEventListener('click', () => applyGridMatrix());
    byId('nUndoMatrixBtn').addEventListener('click', undoGrid);

    // Файлы
    byId('nSaveJsonBtn').addEventListener('click', async () => {
      if (!graph().nodes.length) { App.toast('Сеть пуста — сохранять нечего', true); return; }
      try {
        const res = await App.api('/api/networks/export', { network: S.net, format: 'json' });
        App.downloadFile(res.fileName, res.content, res.mime, false);
        App.toast('Сеть сохранена в ' + res.fileName);
      } catch (err) { App.toast(err.message, true); }
    });
    byId('nSaveCsvBtn').addEventListener('click', async () => {
      if (!graph().nodes.length) { App.toast('Сеть пуста — сохранять нечего', true); return; }
      try {
        const res = await App.api('/api/networks/export', { network: S.net, format: 'adj' });
        App.downloadFile(res.fileName, res.content, res.mime, true);
        App.toast('Матрица пропускных способностей сохранена в ' + res.fileName);
      } catch (err) { App.toast(err.message, true); }
    });
    byId('nLoadFileBtn').addEventListener('click', () => byId('nFileInput').click());
    byId('nFileInput').addEventListener('change', ev => {
      const f = ev.target.files && ev.target.files[0];
      if (!f) return;
      const reader = new FileReader();
      reader.onload = () => { handleLoadedFile(f.name, String(reader.result)); ev.target.value = ''; };
      reader.onerror = () => { App.toast('Не удалось прочитать файл', true); };
      reader.readAsText(f);
    });

    // Очистка
    byId('nClearBtn').addEventListener('click', async () => {
      if (graph().nodes.length && !window.confirm('Удалить все узлы и рёбра сети?')) return;
      S.sel = null;
      try {
        const view = await editReq({ network: S.net, op: 'clear' });
        applyView(view);
        matchPresetForView(view);
      } catch (err) { App.toast(err.message, true); }
    });

    // Исток и сток
    byId('nSrcSelect').addEventListener('change', ev => setSource(parseInt(ev.target.value, 10)));
    byId('nSinkSelect').addEventListener('change', ev => setSink(parseInt(ev.target.value, 10)));

    // Алгоритм
    byId('nPlayBtn').addEventListener('click', async () => {
      const s = await ensureSession();
      if (!s) return;
      if (s.playing) { setPlaying(false); }
      else {
        if (s.idx >= s.steps.length - 1) s.idx = 0;
        setPlaying(true);
        renderSessionUI(); renderCanvas(); renderFlowTable(currentStep());
      }
    });
    byId('nStepBtn').addEventListener('click', async () => {
      const fresh = !S.session;
      const s = await ensureSession();
      if (!s) return;
      setPlaying(false);
      if (!fresh && s.idx < s.steps.length - 1) s.idx++;
      renderSessionUI(); renderCanvas(); renderFlowTable(currentStep());
    });
    byId('nEndBtn').addEventListener('click', async () => {
      const s = await ensureSession();
      if (!s) return;
      setPlaying(false);
      s.idx = s.steps.length - 1;
      renderSessionUI(); renderCanvas(); renderFlowTable(currentStep());
      scrollStepListToBottom();
    });
    byId('nBackBtn').addEventListener('click', () => {
      const s = S.session;
      if (!s) return;
      setPlaying(false);
      if (s.idx > 0) { s.idx--; renderSessionUI(); renderCanvas(); renderFlowTable(currentStep()); }
    });
    byId('nResetBtn').addEventListener('click', () => {
      S.sessionCache.delete(sessionKey()); // «Сброс» — начать с первого шага
      resetSession();
      renderAll();
    });
    byId('nStepDownBtn').addEventListener('click', scrollStepListToBottom);
    byId('nDelayRange').addEventListener('input', ev => { S.delay = parseInt(ev.target.value, 10); byId('nDelayVal').textContent = S.delay; });

    // Стартовая сеть: из черновика браузера или первый пресет
    await populatePresets();
    const draft = restoreState();
    if (draft) {
      try {
        const view = await App.api('/api/network/view', { network: draft });
        S.net = view.network;
        S.adj = view.adj;
        updateSourceSinkSelects();
        renderAll();
        syncGridFromGraph();
        return;
      } catch (e) { /* черновик повреждён — загрузим пресет */ }
    }
    if (S.presets.length) await loadPreset(S.presets[0].fileName, true);
    renderAll();
  }

  return { init };

})();
