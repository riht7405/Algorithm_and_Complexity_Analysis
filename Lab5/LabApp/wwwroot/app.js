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
    const t = document.getElementById('toast');
    t.textContent = msg;
    t.className = 'toast show' + (bad ? ' bad' : '');
    clearTimeout(App._toastTimer);
    App._toastTimer = setTimeout(() => { t.className = 'toast'; }, 4200);
  },

  showMatrixErrors(title, list) {
    const box = document.getElementById('matrixErrorBox');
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

  hideMatrixErrors() { document.getElementById('matrixErrorBox').hidden = true; },

  downloadFile(name, text, mime, bom) {
    const parts = bom ? ['\ufeff', text] : [text];
    const blob = new Blob(parts, { type: mime });
    const a = document.createElement('a');
    a.href = URL.createObjectURL(blob);
    a.download = name;
    document.body.appendChild(a);
    a.click();
    setTimeout(() => { URL.revokeObjectURL(a.href); a.remove(); }, 500);
  }
};

/* ---------- Вкладки (общие для всех заданий) ---------- */

document.addEventListener('DOMContentLoaded', () => {
  document.querySelectorAll('#tabs .tab').forEach(t => {
    t.addEventListener('click', () => {
      const soon = t.classList.contains('soon');
      document.querySelectorAll('#tabs .tab').forEach(x => x.classList.toggle('active', x === t));
      document.querySelectorAll('.tabPage').forEach(p => p.classList.toggle('active', p.id === 'tab-' + t.dataset.tab));
      if (soon) {
        App.toast('Задание ' + t.dataset.tab.slice(4) + ' ещё не реализовано — вкладка появится позже');
        window.scrollTo({ top: 0, behavior: 'smooth' });
      }
    });
  });
  if (typeof GraphTab !== 'undefined' && GraphTab.init) GraphTab.init();
});
