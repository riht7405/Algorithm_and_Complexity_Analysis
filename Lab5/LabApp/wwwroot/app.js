'use strict';
/* ============================================================
   Лабораторная работа №5 · Общие помощники интерфейса:
   обращение к API, уведомления, скачивание файлов, вкладки.
   ============================================================ */

const App = {
  /* Запрос к API. GET — без body; POST — JSON. Ошибки сервера превращаются
     в исключение: message — текст для тоста, errors — список ошибок матрицы. */
  async api(path, body) {
    const res = body === undefined
      ? await fetch(path)
      : await fetch(path, {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify(body)
        });
    let data = {};
    try { data = await res.json(); } catch (e) { /* пустой ответ — пустой объект */ }
    if (!res.ok) {
      const err = new Error(data.error || 'Сервер вернул ошибку ' + res.status);
      err.errors = data.errors || null;
      err.status = res.status;
      throw err;
    }
    return data;
  },

  toast(msg, bad) {
    // Всплывающие уведомления сверху убраны: тост остался только для
    // «Матрица не применена» — сигнала, что в таблице остались ошибки.
    if (!String(msg || '').startsWith('Матрица не применена')) return;
    // Тост лежит внутри активной вкладки: у задания 1 и задания 2 он свой.
    const page = document.querySelector('.tabPage.active');
    const t = (page && page.querySelector('.toast')) || document.getElementById('toast');
    t.textContent = msg;
    t.className = 'toast show' + (bad ? ' bad' : '');
    clearTimeout(App._toastTimer);
    App._toastTimer = setTimeout(() => { t.className = 'toast'; }, 4200);
  },

  showMatrixErrors(title, list) {
    const box = document.querySelector('.tabPage.active .errorBox');
    if (!box) return;
    box.innerHTML = '';
    const h = document.createElement('div');
    h.className = 'errTitle';
    h.textContent = title;
    box.appendChild(h);
    const ul = document.createElement('ul');
    list.slice(0, 12).forEach(t => {
      const li = document.createElement('li');
      li.textContent = t;
      ul.appendChild(li);
    });
    box.appendChild(ul);
    if (list.length > 12) {
      const p = document.createElement('div');
      p.textContent = '… и ещё ' + (list.length - 12) + ' ошибок.';
      box.appendChild(p);
    }
    box.hidden = false;
  },

  hideMatrixErrors() {
    document.querySelectorAll('.errorBox').forEach(b => { b.hidden = true; });
  },

  downloadFile(name, text, mime, bom) {
    const parts = bom ? ['\ufeff', text] : [text];
    const blob = new Blob(parts, { type: mime });
    const a = document.createElement('a');
    a.href = URL.createObjectURL(blob);
    a.download = name;
    document.body.appendChild(a);
    a.click();
    setTimeout(() => { URL.revokeObjectURL(a.href); a.remove(); }, 500);
  },

  /* Отдельное окно «Развернуть»: общий для всех вкладок модальный слой.
     Контент возвращается на своё место при закрытии. */
  Modal: {
    isOpen: false,
    _home: null, _next: null, _node: null,
    open(title, node) {
      if (this.isOpen) this.close();
      this._home = node.parentNode;
      this._next = node.nextSibling;
      this._node = node;
      document.getElementById('modalTitle').textContent = title;
      document.getElementById('modalBody').innerHTML = '';
      document.getElementById('modalBody').appendChild(node);
      document.getElementById('modalBack').hidden = false;
      this.isOpen = true;
    },
    close() {
      if (!this.isOpen) return;
      document.getElementById('modalBack').hidden = true;
      if (this._home && this._node) this._home.insertBefore(this._node, this._next);
      this.isOpen = false;
      this._node = null;
    }
  }
};

/* ---------- Вкладки и общий модальный слой (для всех заданий) ---------- */

document.addEventListener('DOMContentLoaded', () => {
  document.querySelectorAll('#tabs .tab').forEach(t => {
    t.addEventListener('click', () => {
      const soon = t.classList.contains('soon');
      document.querySelectorAll('#tabs .tab').forEach(x => x.classList.toggle('active', x === t));
      document.querySelectorAll('.tabPage').forEach(p => p.classList.toggle('active', p.id === 'tab-' + t.dataset.tab));
      App.Modal.close(); // открытое окно «Развернуть» закрывается при смене вкладки
      if (soon) {
        App.toast('Задание ' + t.dataset.tab.slice(4) + ' ещё не реализовано — вкладка появится позже');
        window.scrollTo({ top: 0, behavior: 'smooth' });
      }
    });
  });
  // Закрытие окна «Развернуть»: кнопка, щелчок по фону и Escape — один обработчик на всё приложение.
  document.getElementById('modalClose').addEventListener('click', () => App.Modal.close());
  document.getElementById('modalBack').addEventListener('pointerdown', ev => {
    if (ev.target === document.getElementById('modalBack')) App.Modal.close();
  });
  document.addEventListener('keydown', ev => {
    if (ev.key === 'Escape' && App.Modal.isOpen) { ev.stopPropagation(); App.Modal.close(); }
  }, true);

  if (typeof GraphTab !== 'undefined' && GraphTab.init) GraphTab.init();
  if (typeof FlowTab !== 'undefined' && FlowTab.init) FlowTab.init();
  if (typeof MstTab !== 'undefined' && MstTab.init) MstTab.init();
  if (typeof SpTab !== 'undefined' && SpTab.init) SpTab.init();
});
