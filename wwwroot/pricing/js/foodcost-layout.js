(function (w) {
  'use strict';

  function init(username, onChange) {
    var grid = document.getElementById('fca-layout');
    var edit = document.getElementById('fca-layout-edit');
    var actions = document.getElementById('fca-layout-actions');
    var status = document.getElementById('fca-layout-status');
    var key = username ? 'ui.fca.layout.v1.' + encodeURIComponent(username) : null;
    var sizes = { small: 'کوچک', third: 'یک‌سوم', half: 'نیم‌عرض', full: 'تمام‌عرض' };
    var cards = new Map();
    var dragged = null;
    var reducedMotion = w.matchMedia('(prefers-reduced-motion: reduce)');

    function tiles() { return Array.from(grid.children); }
    function snapshot() {
      return tiles().map(function (tile) { return { id: tile.dataset.fcaTile, size: tile.dataset.size }; });
    }

    tiles().forEach(function (tile) { cards.set(tile.dataset.fcaTile, tile); });
    var defaults = snapshot();
    function normalize(value) {
      var seen = new Set();
      var valid = (Array.isArray(value) ? value : []).filter(function (entry) {
        if (!entry || !cards.has(entry.id) || seen.has(entry.id)) return false;
        var tile = cards.get(entry.id);
        if (!Object.hasOwn(sizes, entry.size) || (entry.size === 'small' && !tile.classList.contains('fca-kpi'))) return false;
        seen.add(entry.id);
        return true;
      });
      return valid.concat(defaults.filter(function (entry) { return !seen.has(entry.id); }));
    }

    var saved = defaults;
    if (key) {
      try { saved = normalize(JSON.parse(localStorage.getItem(key))); } catch (_) { /* Use the default layout. */ }
    }

    function refresh() {
      var ordered = tiles();
      grid.classList.toggle('fca-reference-grid', ordered.every(function (tile, index) {
        return defaults[index].id === tile.dataset.fcaTile && defaults[index].size === tile.dataset.size;
      }));
      ordered.forEach(function (tile, index) {
        tile.querySelector('[data-layout-position]').value = String(index);
        tile.querySelector('[data-layout-size]').value = tile.dataset.size;
      });
      onChange();
    }

    // Sortable-style motion follows the DOM order and keeps the stored layout independent of animation.
    function arrange(change) {
      if (reducedMotion.matches || !grid.getClientRects().length) {
        change();
        refresh();
        return;
      }
      var boxes = new Map(tiles().map(function (tile) {
        tile.getAnimations().forEach(function (animation) {
          if (animation.id === 'fca-reorder') animation.cancel();
        });
        return [tile, tile.getBoundingClientRect()];
      }));
      change();
      refresh();
      var movements = tiles().map(function (tile) {
        var before = boxes.get(tile), after = tile.getBoundingClientRect();
        return { tile: tile, x: before.left - after.left, y: before.top - after.top };
      });
      movements.forEach(function (motion) {
        if (motion.x || motion.y) {
          var animation = motion.tile.animate([
            { transform: 'translate(' + motion.x + 'px,' + motion.y + 'px)' },
            { transform: 'translate(0,0)' }
          ], { duration: 260, easing: 'cubic-bezier(.2,.75,.25,1)' });
          animation.id = 'fca-reorder';
        }
      });
    }

    function apply(entries) {
      arrange(function () {
        entries.forEach(function (entry) {
          var tile = cards.get(entry.id);
          tile.dataset.size = entry.size;
          grid.append(tile);
        });
      });
    }

    function move(tile, position) {
      var ordered = tiles();
      if (ordered[position] === tile) return;
      var remaining = ordered.filter(function (item) { return item !== tile; });
      arrange(function () { grid.insertBefore(tile, remaining[position] || null); });
    }

    function editorFor(tile) {
      var tools = document.createElement('div');
      tools.className = 'fca-tile-tools';
      var handle = document.createElement('span');
      handle.className = 'fca-drag-handle';
      handle.draggable = true;
      handle.setAttribute('aria-hidden', 'true');
      handle.title = 'بکشید و رها کنید';
      handle.textContent = '⠿';
      var position = document.createElement('select');
      position.dataset.layoutPosition = '';
      position.setAttribute('aria-label', 'جایگاه ' + tile.dataset.title);
      for (var i = 0; i < cards.size; i++) position.add(new Option('جایگاه ' + App.fa(i + 1), String(i)));
      position.addEventListener('change', function () { move(tile, Number(position.value)); position.focus(); });
      var size = document.createElement('select');
      size.dataset.layoutSize = '';
      size.setAttribute('aria-label', 'عرض ' + tile.dataset.title);
      Object.entries(sizes).forEach(function (entry) {
        if (entry[0] !== 'small' || tile.classList.contains('fca-kpi')) size.add(new Option(entry[1], entry[0]));
      });
      size.addEventListener('change', function () { arrange(function () { tile.dataset.size = size.value; }); });
      tools.append(handle, position, size);
      tile.prepend(tools);
    }

    function markDrop(target, edge) {
      var marked = grid.querySelector('[data-drop-edge]');
      if (marked === target && marked?.dataset.dropEdge === edge) return;
      if (marked) delete marked.dataset.dropEdge;
      if (target) target.dataset.dropEdge = edge;
    }

    function dragTarget(event) {
      var target = event.target.closest('[data-fca-tile]');
      if (!target || target === dragged) return null;
      var rect = target.getBoundingClientRect();
      var vertical = rect.width >= grid.clientWidth * .9;
      var before = vertical ? event.clientY < rect.top + rect.height / 2 : event.clientX > rect.left + rect.width / 2;
      return { tile: target, edge: before ? 'before' : 'after' };
    }

    grid.addEventListener('dragstart', function (event) {
      var handle = event.target.closest('.fca-drag-handle');
      if (!handle || !grid.classList.contains('fca-layout-editing')) return;
      dragged = handle.closest('[data-fca-tile]');
      event.dataTransfer.effectAllowed = 'move';
      event.dataTransfer.setData('text/plain', dragged.dataset.fcaTile);
    });
    grid.addEventListener('dragover', function (event) {
      if (!dragged) return;
      event.preventDefault();
      event.dataTransfer.dropEffect = 'move';
      var target = dragTarget(event);
      markDrop(target?.tile, target?.edge);
    });
    grid.addEventListener('dragleave', function (event) {
      if (!grid.contains(event.relatedTarget)) markDrop(null);
    });
    grid.addEventListener('drop', function (event) {
      if (!dragged) return;
      event.preventDefault();
      var target = dragTarget(event);
      markDrop(null);
      arrange(function () {
        if (target) grid.insertBefore(dragged, target.edge === 'before' ? target.tile : target.tile.nextElementSibling);
        else if (event.target === grid) grid.append(dragged);
      });
      dragged = null;
    });
    grid.addEventListener('dragend', function () { dragged = null; markDrop(null); });

    function stopEditing(message) {
      grid.classList.remove('fca-layout-editing');
      actions.hidden = true;
      edit.hidden = false;
      edit.focus();
      status.textContent = message;
    }

    edit.addEventListener('click', function () {
      grid.classList.add('fca-layout-editing');
      edit.hidden = true;
      actions.hidden = false;
      document.getElementById('fca-layout-save').focus();
      status.textContent = 'کارت را بکشید یا جایگاه آن را انتخاب کنید.';
    });
    document.getElementById('fca-layout-save').addEventListener('click', function () {
      var draft = snapshot();
      try {
        if (!key) throw new Error();
        localStorage.setItem(key, JSON.stringify(draft));
      } catch (_) {
        status.textContent = 'ذخیرهٔ چیدمان در این مرورگر ممکن نبود.';
        return;
      }
      saved = draft;
      stopEditing('چیدمان ذخیره شد.');
    });
    document.getElementById('fca-layout-cancel').addEventListener('click', function () {
      apply(saved);
      stopEditing('ویرایش لغو شد.');
    });
    document.getElementById('fca-layout-reset').addEventListener('click', function () {
      apply(defaults);
      status.textContent = 'چیدمان پیش‌فرض اعمال شد. برای نگه‌داشتن آن ذخیره کنید.';
    });

    cards.forEach(editorFor);
    apply(saved);
  }

  w.FoodCostLayout = { init: init };
})(window);
