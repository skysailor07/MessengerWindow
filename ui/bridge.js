// Runs inside the official Facebook messages page.
// Reads what the page already shows and reports it to the desktop window. It never opens chats,
// types or sends on its own: those only happen when the window forwards a user action.
// Uses roles / ARIA / layout instead of Facebook's generated class names, which change constantly.
(function () {
  'use strict';
  if (window.top !== window || window.__messengerWindow || !window.chrome || !window.chrome.webview) return;
  if (location.protocol !== 'https:' || !/(^|\.)(facebook|messenger)\.com$/.test(location.hostname)) return;

  var bridge = window.chrome.webview;
  var MAX_THREADS = 80, MAX_ROWS = 160, MAX_TEXT = 8000;
  var MESSAGE_FONT = 14;      // Bubbles use 15px; names, dates and receipts are smaller.
  var SETTLE = 800, SETTLE_SAME_COMPOSER = 2500, LOADING_LIMIT = 3000;
  var EMOJI = /\p{Extended_Pictographic}|\p{Regional_Indicator}|⃣/u;
  var ids = new WeakMap(), nextId = 1;
  var media = new Map(), nextMedia = 1;
  var lastSent = '', timer = 0, paused = false;
  var current = { key: undefined, since: 0, oldComposer: null };
  var lastComposer = null;
  var rowsById = new Map(), partsById = new Map();      // What each shown message refers to on the page.
  var bases = new Map();                                // Normal size of the writing area, per chat and width.
  var attach = null, panel = null;
  var hold = null, swallow = false, lastHold = 'none';
  var act = null, editing = null, lastAction = 'none', shownMessages = null;
  var replying = null, quickEmojis = new Map(), lastTool = 'none';

  // Only remembers whether the microphone is on, so a running recording is never hidden. Never reads audio.
  var streams = [];
  try {
    var devices = navigator.mediaDevices, capture = devices && devices.getUserMedia;
    if (capture) Object.defineProperty(devices, 'getUserMedia', {
      configurable: true, writable: true,
      value: function () {
        return capture.apply(devices, arguments).then(function (stream) { streams.push(stream); return stream; });
      }
    });
  } catch (e) { }
  ['mouseup', 'pointerup', 'click', 'touchend'].forEach(function (type) {
    addEventListener(type, function (event) {
      if (!swallow) return;
      event.stopImmediatePropagation();
      event.preventDefault();
    }, true);
  });
  function micOn() {
    streams = streams.filter(function (stream) { return stream.getTracks().some(function (track) { return track.readyState === 'live'; }); });
    return streams.length > 0;
  }

  // ---------- text and geometry helpers ----------
  function all(selector, root) { return Array.prototype.slice.call((root || document).querySelectorAll(selector)); }
  function clean(text) { return String(text || '').replace(/[​‎‏‪-‮⁠-⁩﻿]/g, '').replace(/ /g, ' '); }
  function norm(text) { return clean(text).normalize('NFC').replace(/\s+/g, ' ').trim(); }
  function letters(text) { return norm(text).replace(/[^\p{L}\p{N}]/gu, ''); }
  function withoutEmoticons(text) { return norm(text).replace(/(^|\s)[:;=xX8][-']?[DdPpOo03sS()|\/\\*]+(?=\s|$)/g, ' '); }
  function area(el) { var r = el.getBoundingClientRect(); return r.width * r.height; }
  function visible(el) {
    if (!el || !el.isConnected) return false;
    var r = el.getBoundingClientRect();
    if (r.width < 2 || r.height < 2) return false;
    if (el.checkVisibility) return el.checkVisibility({ checkOpacity: true, checkVisibilityCSS: true, opacityProperty: true, visibilityProperty: true });
    return getComputedStyle(el).visibility !== 'hidden';
  }
  // Screen-reader text is often full size inside a 1px or fully clipped box.
  function clipped(el) {
    for (var node = el, depth = 0; node && node !== document.body && depth < 6; node = node.parentElement, depth++) {
      var style = getComputedStyle(node);
      if (/^rect\([01]px,? [01]px,? [01]px,? [01]px\)$/.test(style.clip) || /^inset\((50|100)%/.test(style.clipPath)) return true;
      if (style.overflowX !== 'visible' || style.overflowY !== 'visible') {
        var r = node.getBoundingClientRect();
        if (r.width <= 2 || r.height <= 2) return true;
      }
    }
    return false;
  }
  function onlyEmoji(text) { return !!text && text.length <= 48 && EMOJI.test(text) && /^(?:\p{Extended_Pictographic}|\p{Emoji_Component}|\s)+$/u.test(text); }
  // Ordinary emoji are small. Bigger ones must have nothing but emoji as their description.
  function isEmoji(img) {
    if (img.tagName !== 'IMG' || !img.alt || img.alt.length > 24 || !EMOJI.test(img.alt)) return false;
    var width = img.getBoundingClientRect().width;
    return width <= 48 || (width <= 280 && onlyEmoji(img.alt));
  }
  function textOf(root) {
    var out = '';
    (function walk(node) {
      for (var child = node.firstChild; child; child = child.nextSibling) {
        if (child.nodeType === 3) { out += child.data; continue; }
        if (child.nodeType !== 1) continue;
        var tag = child.tagName.toUpperCase();
        if (tag === 'IMG') out += EMOJI.test(child.alt || '') ? child.alt : '';
        else if (tag === 'BR') out += '\n';
        else if (tag !== 'SVG' && tag !== 'SCRIPT' && tag !== 'STYLE') {
          if (/^(DIV|P|LI|PRE|BLOCKQUOTE)$/.test(tag) && out && out.slice(-1) !== '\n') out += '\n';
          walk(child);
        }
      }
    })(root);
    return clean(out).replace(/\n{3,}/g, '\n\n').trim().slice(0, MAX_TEXT);
  }
  // Top-most visible elements that directly own text (or an emoji image).
  function leaves(root, except) {
    var out = [];
    (function walk(el) {
      if (el === except || /^(svg|script|style)$/i.test(el.tagName)) return;
      for (var node = el.firstChild; node; node = node.nextSibling) {
        if ((node.nodeType === 3 && clean(node.data).trim()) || (node.nodeType === 1 && isEmoji(node))) {
          if (visible(el) && !clipped(el)) out.push(el);
          return;
        }
      }
      for (var child = el.firstElementChild; child; child = child.nextElementSibling) walk(child);
    })(root);
    return out;
  }
  function textRect(el) {
    var range = document.createRange();
    range.selectNodeContents(el);
    var r = range.getBoundingClientRect();
    return r.width ? r : el.getBoundingClientRect();
  }
  function idOf(el) {
    if (!ids.has(el)) ids.set(el, nextId++);
    return ids.get(el);
  }
  function fontSize(el) { return parseFloat(getComputedStyle(el).fontSize) || 0; }

  // ---------- images ----------
  function sourceOf(el) { return el.currentSrc || el.src || el.getAttribute('href') || el.getAttribute('xlink:href') || ''; }
  function remote(src) {
    try {
      var url = new URL(src, location.href);
      return url.protocol === 'https:' && /(^|\.)(fbcdn\.net|facebook\.com|fbsbx\.com)$/.test(url.hostname) ? url.href : '';
    } catch (e) { return ''; }
  }
  // Encrypted chats expose pictures as blob: URLs that only this page can read, so pass a small copy.
  function remember(src) {
    var known = media.get(src);
    if (!known) {
      known = { ref: 'm' + nextMedia++, sent: false };
      media.set(src, known);
      if (media.size > 120) media.delete(media.keys().next().value);
    }
    return known;
  }
  function sendCopy(known, img, limit) {
    try {
      var scale = Math.min(1, limit / Math.max(img.naturalWidth, img.naturalHeight));
      var canvas = document.createElement('canvas');
      canvas.width = Math.max(1, Math.round(img.naturalWidth * scale));
      canvas.height = Math.max(1, Math.round(img.naturalHeight * scale));
      canvas.getContext('2d').drawImage(img, 0, 0, canvas.width, canvas.height);
      bridge.postMessage({ type: 'media', ref: known.ref, data: canvas.toDataURL('image/webp', 0.85) });
      known.sent = true;
    } catch (e) { }
    return known.sent;
  }
  function picture(el) {
    var src = sourceOf(el), link = remote(src);
    if (link) return { src: link };
    if (!/^(blob|data):/.test(src) || el.tagName !== 'IMG' || !el.complete || !el.naturalWidth) return null;
    var known = remember(src);
    return known.sent || sendCopy(known, el, 720) ? { ref: known.ref } : null;
  }
  // The same for a picture that is not an <img>, such as a sticker drawn as a background. It is loaded once, then read again.
  function pictureOf(src, limit) {
    var link = remote(src);
    if (link) return { src: link };
    if (!/^(blob:|data:image\/)/.test(src)) return null;
    var known = remember(src);
    if (known.sent) return { ref: known.ref };
    if (!known.loading) {
      var img = known.loading = new Image();
      img.onload = function () { if (sendCopy(known, img, limit)) schedule(); };
      img.src = src;
    }
    return null;
  }

  // ---------- page structure ----------
  function keyOf(path) {
    var match = /^\/messages\/((?:e2ee\/)?t\/[A-Za-z0-9][A-Za-z0-9._-]{0,120})\/?$/.exec(path);
    return match ? match[1] : '';
  }
  function activeKey() { return keyOf(location.pathname); }
  function threadLinks() {
    var seen = {}, out = [];
    all('a[href*="/messages/"]').some(function (link) {
      var key = '';
      try { key = keyOf(new URL(link.href, location.href).pathname); } catch (e) { }
      if (!key || seen[key] || link.closest('[role="main"],[role="dialog"]') || !visible(link)) return false;
      seen[key] = true;
      out.push({ key: key, link: link });
      return out.length >= MAX_THREADS;
    });
    return out;
  }
  function view() {
    var main = all('[role="main"]').filter(visible).sort(function (a, b) { return area(b) - area(a); })[0] || null;
    if (!main) return { main: null, composer: null, log: null };
    var boxes = all('[role="textbox"][contenteditable="true"]', main).filter(visible);
    var composer = boxes.length === 1 ? boxes[0] : null;   // Two editors means we cannot be sure: refuse.
    function usable(el) { return visible(el) && !(composer && el.contains(composer)); }
    function largest(list) { return list.filter(usable).sort(function (a, b) { return area(b) - area(a); })[0] || null; }
    var log = largest(all('[role="log"],[role="grid"],[role="feed"]', main)) ||
      largest(all('div', main).filter(function (el) {
        return el.scrollHeight > el.clientHeight + 40 && /(auto|scroll)/.test(getComputedStyle(el).overflowY);
      }));
    return { main: main, composer: composer, log: log };
  }
  function scroller(el) {
    for (var node = el; node && node !== document.body; node = node.parentElement)
      if (node.scrollHeight > node.clientHeight + 4 && /(auto|scroll)/.test(getComputedStyle(node).overflowY)) return node;
    return null;
  }
  function headerNames(v) {
    if (!v.main) return [];
    var limit = v.main.getBoundingClientRect().top + 96;
    return leaves(v.main, v.log).filter(function (el) { return el.getBoundingClientRect().top < limit; })
      .map(function (el) { return norm(textOf(el)); });
  }
  // "Active now" or "Active 5m ago", as shown under the name.
  function presenceOf(v, name) {
    if (!v.main || !name) return null;
    var limit = v.main.getBoundingClientRect().top + 96, pattern = /在線|線上|上線|在线|\bactive\b|\bonline\b/i;
    var texts = leaves(v.main, v.log).filter(function (el) {
      return el.getBoundingClientRect().top < limit && !el.closest('[role="button"],button');
    }).map(function (el) { return norm(textOf(el)); });
    all('[aria-label]', v.main).forEach(function (el) {
      if (el.getBoundingClientRect().top < limit && !(v.log && v.log.contains(el)) && !el.closest('[role="button"],button,a') && visible(el)) texts.push(norm(el.getAttribute('aria-label')));
    });
    var text = texts.filter(function (value) { return value !== name && value.length <= 40 && pattern.test(value); })[0];
    if (!text) return null;
    var ago = /(\d{1,3})\s*(分鐘|分钟|分|小時|小时|天|日|minutes?|mins?|m|hours?|hrs?|h|days?|d)(?![a-z])/i.exec(text);
    if (ago) return { text: text, amount: parseInt(ago[1], 10), unit: /^(分|m)/i.test(ago[2]) ? 'm' : /^(小|h)/i.test(ago[2]) ? 'h' : 'd' };
    return { text: text, now: !/\d|最近|曾|離線|离线|不在|offline|inactive|recent|last|was/i.test(text) };
  }
  function floating() {
    return all('[role="dialog"],[role="alertdialog"],[role="menu"],[role="listbox"],[role="tooltip"]').filter(function (el) {
      var r = el.getBoundingClientRect();
      return r.width >= 40 && r.height >= 20 && visible(el) && !el.querySelector('[role="main"]') && !el.closest('[role="navigation"]');
    });
  }
  // Pickers are dialogs too. Only a modal one, or one that covers the chat, needs an answer first.
  function blockingDialog(v) {
    var target = v.composer || v.main, covered = false;
    if (target) {
      var r = target.getBoundingClientRect(), top = document.elementFromPoint(r.left + r.width / 2, r.top + r.height / 2);
      covered = !!top && !target.contains(top) && !top.contains(target);
    }
    return floating().filter(function (el) {
      var role = el.getAttribute('role'), r = el.getBoundingClientRect();
      if (!/dialog/.test(role) || r.width < 200 || r.height < 100 || el.closest('[role="main"]')) return false;
      return covered || role === 'alertdialog' || el.getAttribute('aria-modal') === 'true';
    }).sort(function (a, b) { return area(b) - area(a); })[0] || null;
  }
  // Largest block around the editor that does not include the messages.
  function footerOf(v) {
    if (!v.composer) return null;
    var node = v.composer, limit = v.main.getBoundingClientRect().height * 0.6;
    while (node.parentElement && node.parentElement !== v.main && !(v.log && node.parentElement.contains(v.log)) &&
      node.parentElement.getBoundingClientRect().height < limit) node = node.parentElement;
    return node;
  }
  function logBox(v) {
    if (!v.log) return null;
    var box = scroller(v.log);
    return (box && v.main.contains(box) && !(v.composer && box.contains(v.composer)) ? box : v.log).getBoundingClientRect();
  }
  // The toolbar plus any reply or file preview, which can sit between it and the messages.
  function writingBox(v) {
    var footer = footerOf(v);
    if (!footer) return null;
    var r = footer.getBoundingClientRect(), log = logBox(v);
    var top = log && log.bottom <= r.top + 2 && r.top - log.bottom < 320 ? log.bottom : r.top;
    return { left: r.left, top: Math.min(top, r.top), right: r.right, bottom: r.bottom };
  }
  function measure(v) {
    var footer = footerOf(v), box = writingBox(v);
    if (!footer) return null;
    function inside(el) {
      if (footer.contains(el)) return true;
      if (v.log && v.log.contains(el)) return false;
      var r = el.getBoundingClientRect();
      return r.top >= box.top - 2 && r.bottom <= box.bottom + 2 && r.left >= box.left - 2 && r.right <= box.right + 2;
    }
    var list = all('[role="button"],button', v.main).filter(function (el) { return visible(el) && inside(el); });
    return {
      height: box.bottom - box.top + footer.getBoundingClientRect().height, buttons: list.length, list: list,
      media: all('img,video,canvas', v.main).filter(function (el) {
        return visible(el) && inside(el) && !isEmoji(el) && el.getBoundingClientRect().width >= 28;
      }).length,
      texts: leaves(v.main, v.log).filter(function (el) {
        return inside(el) && !v.composer.contains(el) && !el.closest('[role="button"],button');
      }).map(function (el) { return norm(textOf(el)); })
    };
  }
  function baseOf() { return bases.get(activeKey() + '|' + innerWidth); }
  // true: a reply or file is waiting in the official writing area. null: cannot tell while it has text.
  function staged(v) {
    var now = measure(v);
    if (!now || textOf(v.composer)) return null;
    var id = activeKey() + '|' + innerWidth, base = baseOf();
    if (!base || now.height < base.height) {
      bases.set(id, base = now);
      if (bases.size > 60) bases.delete(bases.keys().next().value);
    }
    return now.height > base.height + 16 && now.buttons > base.buttons;
  }
  // What the preview says, such as who is being replied to.
  function previewTexts(v) {
    var now = measure(v), base = baseOf();
    if (!now || !base) return [];
    return now.texts.filter(function (text) { return text && base.texts.indexOf(text) < 0; }).slice(0, 3)
      .map(function (text) { return text.slice(0, 200); });
  }
  // A reply counts only if it was started from the message menu and is still there.
  function replyState(v) {
    if (!replying) return null;
    var waiting = replying.key === activeKey() ? staged(v) : false;
    if (waiting === false) { replying = null; return null; }
    if (waiting === true) replying.texts = previewTexts(v);
    return replying.texts;
  }
  function filesShown(v) {
    var now = measure(v);
    if (!attach || !now || v.composer !== attach.composer) return false;
    // Next to a reply, files may add no height. Then look for a new button together with a picture or name.
    var before = attach.before, taller = now.height > before.height + 16, buttons = now.buttons > before.buttons, media = now.media > before.media;
    var named = now.texts.some(function (text) { return text && before.texts.indexOf(text) < 0; });
    return (taller && (buttons || media)) || (buttons && (media || named));
  }
  function busyIn(el) { return !!el && all('[role="progressbar"]', el).some(visible); }
  function releaseInput() {
    all('[data-messenger-window-files]').forEach(function (input) {
      if (attach && attach.own === input) input.remove(); else input.removeAttribute('data-messenger-window-files');
    });
  }
  function pageKind(hasThreads) {
    if (document.querySelector('input[type="password"]') || /^\/(login|checkpoint|two_step|two_factor|recover|consent)/.test(location.pathname)) return 'login';
    if (!/^\/messages(\/|$)/.test(location.pathname)) return 'other';
    return hasThreads ? 'messages' : 'loading';
  }

  // ---------- toolbar ----------
  var TOOLS = { voice: /voice|audio|語音|錄音|语音|录音/i, sticker: /sticker|貼圖|贴图/i, gif: /gif/i };
  var TOOL_ORDER = { voice: 0, sticker: 2, gif: 3 };   // Facebook's order: voice, file, sticker, GIF.
  var EMOJI_TEXT = /(?:\p{Regional_Indicator}{2}|\p{Extended_Pictographic}(?:\uFE0F|\p{Emoji_Modifier})?(?:\u200D\p{Extended_Pictographic}(?:\uFE0F|\p{Emoji_Modifier})?)*)/u;
  function innermost(list) {
    return list.filter(function (el) { return !list.some(function (other) { return other !== el && el.contains(other); }); });
  }
  function labelOf(el) { return norm(el.getAttribute('aria-label') || el.textContent); }
  function toolButton(v, name) {
    var now = measure(v);
    if (!now) return null;
    var buttons = innermost(now.list), edge = v.composer.getBoundingClientRect().left;
    var named = buttons.filter(function (el) { return TOOLS[name].test(labelOf(el)); });
    if (named.length === 1) return { el: named[0], how: 'label' };
    var left = buttons.filter(function (el) { return el.getBoundingClientRect().right <= edge + 8; })
      .sort(function (a, b) { return a.getBoundingClientRect().left - b.getBoundingClientRect().left; });
    return !named.length && left.length === 4 ? { el: left[TOOL_ORDER[name]], how: 'position' } : null;
  }
  // The emoji chosen for this chat and its button. The thumbs-up is a drawing, so it is found by its label.
  function quickButton(v) {
    var now = v.composer && !textOf(v.composer) ? measure(v) : null;
    if (!now) return null;
    var edge = v.composer.getBoundingClientRect().right;
    // Only the last button can be it. Never fall back to others, such as the one that opens the emoji list.
    var last = innermost(now.list).filter(function (el) {
      return el.getBoundingClientRect().left >= edge - 8 && !/(choose|select|pick|open|選擇|选择|開啟|打开).*(emoji|表情)/i.test(labelOf(el));
    }).sort(function (a, b) { return b.getBoundingClientRect().left - a.getBoundingClientRect().left; })[0];
    if (!last) return null;
    var match = EMOJI_TEXT.exec(textOf(last)) || EMOJI_TEXT.exec(last.getAttribute('aria-label') || '');
    if (match) return { el: last, emoji: match[0].slice(0, 24) };
    return /\blike\b|讚|赞/i.test(labelOf(last)) ? { el: last, emoji: '' } : null;
  }
  // The button becomes Send while there is text, and changes while held, so remember what it was.
  function quickEmoji(v) {
    var key = activeKey();
    if (!hold && v.composer && !textOf(v.composer)) {
      var found = quickButton(v);
      quickEmojis.set(key, { emoji: found ? found.emoji : '', grow: !!found });
      if (quickEmojis.size > 60) quickEmojis.delete(quickEmojis.keys().next().value);
    }
    return quickEmojis.get(key) || { emoji: '', grow: false };
  }
  // Heights of the button and of its emoji, which can also be a copy drawn elsewhere while it grows.
  function holdHeights(v) {
    var picture = 0;
    all('img,svg').forEach(function (el) {
      var ours = hold.el.contains(el), copy = el.tagName === 'IMG' && !!hold.emoji && el.alt === hold.emoji;
      if ((!ours && !copy) || (v.log && v.log.contains(el)) || !visible(el)) return;
      // The conversation list can show the same emoji.
      if (!ours && el.closest('[role="navigation"],a[href*="/messages/"]')) return;
      picture = Math.max(picture, el.getBoundingClientRect().height);
    });
    return { button: hold.el.getBoundingClientRect().height, picture: picture };
  }
  function lastOwn(v) {
    var own = readMessages(v).filter(function (entry) { return entry.side === 'out' && entry.kind !== 'receipt'; });
    return own.length ? own[own.length - 1].id : '';
  }

  // ---------- conversation list ----------
  var TIME = /^(?:\d{1,2}[:：]\d{2}|[上下]午|凌晨|\d+\s*(?:秒|分|小時|天|日|週|周|個?月|年|s|m|h|d|w|y|min|hr)|剛剛|昨天|週[一二三四五六日]|星期|now|yesterday|(?:mon|tue|wed|thu|fri|sat|sun|jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec)[a-z]*\b|\d{1,4}[\/年月-])/i;
  function readThread(item) {
    var parts = leaves(item.link), lines = [];
    parts.forEach(function (el) {
      var r = el.getBoundingClientRect(), middle = r.top + r.height / 2, line = lines[lines.length - 1];
      if (!line || Math.abs(line.middle - middle) > 8) lines.push(line = { middle: middle, parts: [] });
      line.parts.push(el);
    });
    if (!lines.length) return null;
    var name = norm(lines[0].parts.length ? textOf(lines[0].parts[0]) : '');
    if (!name) return null;
    var rest = lines[0].parts.slice(1), bold = false;
    lines.slice(1).forEach(function (line) { rest = rest.concat(line.parts); });
    var time = '', pieces = [];
    rest.forEach(function (el, index) {
      var text = norm(textOf(el)), bare = text.replace(/^[·•\s]+/, '');
      if (!bare) return;
      if (!time && index > 0 && index === rest.length - 1 && bare.length <= 16 && TIME.test(bare)) { time = bare; return; }
      if ((parseInt(getComputedStyle(el).fontWeight, 10) || 400) >= 600) bold = true;
      pieces.push(text);
    });
    var row = item.link.closest('[role="row"],[role="listitem"],li') || item.link;
    var unread = bold || all('[aria-label]', row).some(function (el) {
      return /^(mark as read|標示為已讀|標為已讀|标为已读)$/i.test(norm(el.getAttribute('aria-label')));
    });
    var pictures = all('img,image', item.link).filter(function (el) {
      return !isEmoji(el) && el.getBoundingClientRect().width >= 20;
    }).map(picture).filter(Boolean).slice(0, 2);
    return {
      key: item.key, name: name.slice(0, 200), time: time, unread: unread, pictures: pictures,
      snippet: pieces.join(' ').replace(/\s*[·•]\s*$/, '').slice(0, 300)
    };
  }

  // ---------- stickers ----------
  // Facebook names stickers in the text for screen readers. Some are pictures, others are drawn as a background or on a canvas.
  var STICKER = /貼圖|贴图|sticker|スタンプ|ステッカー/i;
  var sizes = new Map(), motions = new WeakMap(), canvases = new WeakMap(), watching = [];
  function backgroundOf(style) {
    var match = /^url\("((?:[^"\\]|\\.)*)"\)$/.exec(style.backgroundImage);
    return match ? match[1].replace(/\\(.)/g, '$1') : '';
  }
  function naturalSize(src) {
    var size = sizes.get(src);
    if (size) return size.length ? size : null;
    if (sizes.size > 60) sizes.delete(sizes.keys().next().value);
    var img = new Image();
    sizes.set(src, []);
    img.onload = function () { sizes.set(src, [img.naturalWidth, img.naturalHeight]); schedule(); };
    img.src = src;
    return null;
  }
  // Animated stickers are a sheet of frames. The page moves the sheet to show one frame at a time.
  function sheetOf(el, style, src) {
    var r = el.getBoundingClientRect(), w = r.width, h = r.height, size = style.backgroundSize;
    if (size === 'contain' || size === 'cover') return { cols: 1, rows: 1, w: w, h: h };
    var parts = size.split(' ');
    if (parts.length === 1) parts.push('auto');
    var length = function (part, box) { return /px$/.test(part) ? parseFloat(part) : /%$/.test(part) ? parseFloat(part) / 100 * box : NaN; };
    var sw = length(parts[0], w), sh = length(parts[1], h);
    if (isNaN(sw) || isNaN(sh)) {
      var natural = naturalSize(src);
      if (!natural || !natural[0] || !natural[1]) return null;
      if (isNaN(sw) && isNaN(sh)) { sw = natural[0]; sh = natural[1]; }
      else if (isNaN(sw)) sw = sh * natural[0] / natural[1];
      else sh = sw * natural[1] / natural[0];
    }
    var cols = Math.round(sw / w), rows = Math.round(sh / h);
    // Anything else is a picture cut to its box, or something unknown. Leave it as it was.
    if (cols < 1 || rows < 1 || cols * rows > 144 || Math.abs(sw - cols * w) > cols + 1 || Math.abs(sh - rows * h) > rows + 1) return null;
    return { cols: cols, rows: rows, w: w, h: h };
  }
  function frameAt(el, sheet) {
    var position = getComputedStyle(el).backgroundPosition.split(',')[0].trim().split(/\s+/);
    var offset = function (part, box, count) {
      if (/px$/.test(part)) return -parseFloat(part) / box;
      if (/%$/.test(part)) return count > 1 ? parseFloat(part) / 100 * (count - 1) : 0;
      return 0;
    };
    var x = offset(position[0] || '0px', sheet.w, sheet.cols), y = offset(position[1] || '0px', sheet.h, sheet.rows), col = Math.round(x), row = Math.round(y);
    if (Math.abs(x - col) > 0.05 || Math.abs(y - row) > 0.05 || col < 0 || row < 0 || col >= sheet.cols || row >= sheet.rows) return -1;
    return row * sheet.cols + col;
  }
  // Watch how the page plays a sheet for a few seconds. Only a whole loop seen in order is copied; otherwise the sticker stays still.
  function motionOf(el, sheet) {
    var known = motions.get(el);
    if (known || watching.length >= 12) return known || null;
    known = { first: Math.max(0, frameAt(el, sheet)), frames: 1, interval: 0 };
    motions.set(el, known);
    watching.push({ el: el, sheet: sheet, known: known, seen: [], times: [], start: Date.now() });
    if (watching.length === 1) setTimeout(watch, 15);
    return known;
  }
  function watch() {
    var now = performance.now();
    watching = watching.filter(function (item) {
      var index = item.el.isConnected ? frameAt(item.el, item.sheet) : -2;
      if (index === -2 || Date.now() - item.start > 6000) return false;
      if (index < 0 || index === item.seen[item.seen.length - 1]) return true;
      item.seen.push(index);
      item.times.push(now);
      if (item.seen.length < 3 || index !== item.seen[0]) return item.seen.length < 200;
      var loop = item.seen.slice(0, -1), count = loop.length, interval = Math.round((now - item.times[1]) / (count - 1));
      if (interval >= 20 && interval <= 2000 && loop.every(function (frame, i) { return frame < count && loop[(i + 1) % count] === (frame + 1) % count; })) {
        item.known.frames = count;
        item.known.interval = interval;
        schedule();
      }
      return false;
    });
    if (watching.length) setTimeout(watch, 15);
  }
  function sheetArt(el) {
    var style = getComputedStyle(el), src = backgroundOf(style), sheet = src && sheetOf(el, style, src);
    if (!sheet) return null;
    var many = sheet.cols * sheet.rows > 1, data = pictureOf(src, many ? 1440 : 720);
    if (!data) return null;
    var entry = { kind: many || STICKER.test(el.getAttribute('aria-label') || '') ? 'sticker' : 'image', text: '', picture: data, width: Math.round(sheet.w), height: Math.round(sheet.h) };
    if (many) {
      var motion = motionOf(el, sheet), playing = !!motion && motion.frames > 1;
      entry.cols = sheet.cols;
      entry.rows = sheet.rows;
      entry.frame = playing || !motion ? 0 : motion.first;
      if (playing) { entry.frames = motion.frames; entry.interval = motion.interval; }
    }
    return entry;
  }
  // Some stickers are drawn on a canvas. Copy it once it shows something.
  function canvasArt(el) {
    var known = canvases.get(el);
    if (!known) canvases.set(el, known = { tries: 0, ref: '' });
    if (!known.ref) {
      if (known.tries >= 99) return null;
      try {
        var scale = Math.min(1, 360 / Math.max(el.width, el.height, 1)), copy = document.createElement('canvas'), g = copy.getContext('2d');
        copy.width = Math.max(1, Math.round(el.width * scale));
        copy.height = Math.max(1, Math.round(el.height * scale));
        g.drawImage(el, 0, 0, copy.width, copy.height);
        var pixels = g.getImageData(0, 0, copy.width, copy.height).data, shown = false;
        for (var i = 3; i < pixels.length && !shown; i += 16) shown = pixels[i] > 8;
        if (!shown) { if (known.tries++ < 6) setTimeout(schedule, 500); return null; }
        known.ref = 'm' + nextMedia++;
        bridge.postMessage({ type: 'media', ref: known.ref, data: copy.toDataURL('image/webp', 0.85) });
      } catch (e) { known.tries = 99; return null; }
    }
    var r = el.getBoundingClientRect();
    return { kind: 'sticker', text: '', picture: { ref: known.ref }, width: Math.round(r.width), height: Math.round(r.height) };
  }

  // ---------- messages ----------
  function sideOf(r, frame, bubble) {
    var left = r.left - frame.left, right = frame.right - r.right;
    if (!bubble && Math.abs(left - right) <= Math.max(16, frame.width * 0.04)) return 'center';
    return right < left ? 'out' : 'in';
  }
  function hasBubble(el, row) {
    for (var node = el; node && node !== row; node = node.parentElement) {
      var style = getComputedStyle(node);
      var painted = style.backgroundImage !== 'none' || !/^(transparent|rgba\(\d+, \d+, \d+, 0\))$/.test(style.backgroundColor);
      if (painted && (parseFloat(style.borderTopLeftRadius) >= 8 || parseFloat(style.borderBottomRightRadius) >= 8)) return true;
    }
    return false;
  }
  // Facebook draws a removed message as an outline without a fill.
  function hollow(el, row) {
    for (var node = el; node && node !== row; node = node.parentElement) {
      var style = getComputedStyle(node);
      if (!(parseFloat(style.borderTopLeftRadius) >= 8 || parseFloat(style.borderBottomRightRadius) >= 8)) continue;
      if (style.backgroundImage !== 'none' || !/^(transparent|rgba\(\d+, \d+, \d+, 0\))$/.test(style.backgroundColor)) return false;
      var outlined = ['Top', 'Right', 'Bottom', 'Left'].every(function (side) {
        return parseFloat(style['border' + side + 'Width']) >= 0.5 && style['border' + side + 'Style'] !== 'none' &&
          !/^(transparent|rgba\(\d+, \d+, \d+, 0\))$/.test(style['border' + side + 'Color']);
      });
      if (outlined) return true;
    }
    return false;
  }
  var REMOVED = [
    /^(.{1,60}?)\s*(?:已經|已)?\s*(?:收回|刪除|移除)了?\s*(?:一則|這則|1\s*則)?\s*訊息[。.]?$/,
    /^(.{1,60}?)\s+(?:unsent|removed|deleted)\s+(?:a|this|the)\s+message\.?$/i
  ];
  // Anyone can type these words, so they must be outlined or name the person whose message it is.
  function isRemoved(entry, outlined) {
    var match = null, text = norm(entry.text);
    REMOVED.some(function (pattern) { match = pattern.exec(text); return !!match; });
    if (!match) return false;
    var who = norm(match[1]), me = /^(你|您|you)$/i.test(who);
    if (outlined) return true;
    return entry.side === 'out' ? me : !me && !!entry.sender && (entry.sender === who || entry.sender.split(' ')[0] === who);
  }
  function blockOf(leaf, row) {
    var block = leaf;
    for (var node = leaf; node && node !== row; node = node.parentElement)
      if (node.getAttribute('dir') === 'auto') block = node;
    return block;
  }
  function externalUrl(link) {
    try {
      var url = new URL(link.href, location.href);
      if (/(^|\.)facebook\.com$/.test(url.hostname) && url.pathname === '/l.php') url = new URL(url.searchParams.get('u'));
      return /^https?:$/.test(url.protocol) ? url.href.slice(0, 2000) : '';
    } catch (e) { return ''; }
  }
  // Every message has text for screen readers: "Enter, Message sent <time> by <sender>: <message>".
  // It is more reliable than layout for who sent a message and when, but must not be shown as a message.
  var LABEL_START = /^(?:輸入|进入|Enter)\s*[，,]/i;
  var LABELS = [
    /^輸入\s*[，,]\s*訊息已在\s*([\s\S]{1,60}?)\s*由\s*([\s\S]{1,120}?)\s*傳送\s*[：:]\s*([\s\S]*)$/,
    /^Enter\s*,\s*Message sent\s+([\s\S]{1,60}?)\s+by\s+([\s\S]{1,120}?)\s*:\s*([\s\S]*)$/i
  ];
  function parseLabel(text) {
    var match = null;
    LABELS.some(function (pattern) { match = pattern.exec(clean(text).trim()); return !!match; });
    return match && { time: norm(match[1]), sender: norm(match[2]).slice(0, 80), mine: /^(你|您|you)$/i.test(norm(match[2])), text: match[3].trim().slice(0, MAX_TEXT) };
  }
  function readLabels(row) {
    var out = [], walker = document.createTreeWalker(row, NodeFilter.SHOW_TEXT), node;
    while ((node = walker.nextNode())) {
      if (!LABEL_START.test(clean(node.data).trim())) continue;
      var parent = node.parentElement, hidden = !visible(parent) || clipped(parent);
      // Anyone can type these words. A real message is visible and uses the message text size.
      if (!hidden && fontSize(parent) >= MESSAGE_FONT) continue;
      var label = parseLabel(textOf(parent)) || parseLabel(textOf(blockOf(parent, row)));
      if (label) { label.el = parent; label.hidden = hidden; label.all = norm(textOf(blockOf(parent, row))); out.push(label); }
    }
    // A quoted message can contain the same words too, but a quote is never hidden.
    if (out.some(function (label) { return label.hidden; })) {
      var spare = out.filter(function (label) { return !label.hidden; });
      out = out.filter(function (label) { return label.hidden; });
      out.spare = spare;
    }
    if (!out.length) all('[aria-label]', row).some(function (el) {
      var label = parseLabel(el.getAttribute('aria-label'));
      if (label) out.push(label);
      return !!label;
    });
    return out;
  }
  // Unknown languages: "<something with a time>: <the same message>" in small text is also a label.
  function repeats(text, message) {
    var start = text.slice(0, -message.length);
    return !!message && text.length > message.length && text.slice(-message.length) === message && /[：:]\s*$/.test(start) && /\d[:：.]\d\d/.test(start);
  }
  function readRow(row, frame) {
    var found = [], small = [], used = act && act.row === row ? toolbar() : [], base = idOf(row), labels = readLabels(row);
    rowsById.set(String(base), row);
    function add(entry, r, el) { entry.top = r.top; entry.bottom = r.bottom; entry.el = el; found.push(entry); return entry; }
    function taken(el) { return used.some(function (other) { return other.contains(el); }); }

    all('a[href]', row).forEach(function (link) {
      if (!visible(link) || taken(link) || link.parentElement.closest('[dir="auto"]')) return;
      var r = link.getBoundingClientRect(), file = link.hasAttribute('download') || /^blob:/.test(link.href);
      var url = file ? '' : externalUrl(link), title = norm(textOf(link));
      if (file) add({ kind: 'file', side: sideOf(r, frame, true), text: title.slice(0, 200) }, r, link);
      else if (url && title && r.height >= 48 && !/(^|\.)(facebook|messenger)\.com$/.test(new URL(url).hostname))
        add({ kind: 'link', side: sideOf(r, frame, true), text: title.slice(0, 300), url: url }, r);
      else return;
      used.push(link);
    });

    all('video,audio', row).forEach(function (el) {
      var shown = visible(el) ? el : el.parentElement;
      if (taken(el) || !visible(shown)) return;
      var r = shown.getBoundingClientRect();
      var source = el.currentSrc || el.src || (el.querySelector('source') || {}).src || '';
      add({ kind: el.tagName.toLowerCase(), side: sideOf(r, frame, true), text: '', src: remote(source) }, r, el);
      used.push(shown);
    });

    var avatar = null, sender = '';
    all('img,image', row).forEach(function (el) {
      if (taken(el) || isEmoji(el) || !visible(el)) return;
      var r = el.getBoundingClientRect(), side = sideOf(r, frame, false);
      if (r.width < 56 || r.height < 40) {
        if (!avatar && side === 'in' && r.width >= 16 && r.left - frame.left < 72) {
          avatar = picture(el);
          sender = norm(el.alt || el.getAttribute('aria-label') || '').slice(0, 80);
        }
        return;
      }
      if (side === 'center') return;
      var data = picture(el);
      add({ kind: data ? 'image' : 'other', side: side, text: '', picture: data }, r, el);
    });

    // Stickers drawn as a background or on a canvas. A canvas counts only when Facebook says it is a sticker,
    // because voice messages draw on one too and must still open where they can be played.
    var named = labels.some(function (label) { return STICKER.test(label.text); });
    all('[role="img"],[style*="background"],canvas', row).forEach(function (el) {
      if (taken(el) || !visible(el) || textOf(el) || (el.tagName !== 'CANVAS' && el.querySelector('img,video,canvas'))) return;
      var r = el.getBoundingClientRect();
      if (r.width < 56 || r.height < 40 || r.width > 520 || r.height > 520 || sideOf(r, frame, false) === 'center') return;
      var art = el.tagName !== 'CANVAS' ? sheetArt(el) : named || STICKER.test(el.getAttribute('aria-label') || '') ? canvasArt(el) : null;
      if (!art) return;
      art.side = sideOf(r, frame, false);
      add(art, r, el);
      used.push(el);
    });

    var blocks = [];
    leaves(row).forEach(function (leaf) {
      if (taken(leaf) || leaf.closest('h1,h2,h3,h4,h5,h6,[role="heading"],[role="toolbar"],[role="menu"]')) return;
      if (labels.some(function (label) { return label.el && (label.el.contains(leaf) || leaf.contains(label.el)); })) return;
      if (!labels.length && fontSize(leaf) < MESSAGE_FONT && LABEL_START.test(norm(textOf(leaf)))) return;
      var block = blockOf(leaf, row);
      if (blocks.indexOf(block) < 0) { blocks.push(block); block.__leaf = leaf; }
    });
    blocks.forEach(function (block) {
      var leaf = block.__leaf, text = textOf(block);
      delete block.__leaf;
      if (!text) return;
      var r = textRect(block), bubble = hasBubble(block, row), side = sideOf(r, frame, bubble);
      var icons = all('img', block).filter(isEmoji);
      var emojiOnly = icons.length && !letters(text) && !clean(block.textContent).trim();
      // A tiny emoji on its own is a reaction badge, not a message.
      if (emojiOnly && icons[0].getBoundingClientRect().height < 20) { small.push({ reaction: text, r: r }); return; }
      if (fontSize(leaf) < MESSAGE_FONT && !emojiOnly) {
        if (bubble) add({ kind: 'quote', side: side, text: text }, r);
        else small.push({ text: text, side: side, r: r });
        return;
      }
      var entry = add({ kind: side === 'center' ? 'note' : 'text', side: side, text: text }, r, block);
      entry.outlined = hollow(block, row);
      if (onlyEmoji(text)) entry.size = Math.round(icons.length ? icons[0].getBoundingClientRect().height : fontSize(leaf));
    });

    // Never drop a message silently: point to the official page when its type is unknown.
    if (!found.length && !small.length) {
      var odd = all('[role="img"],[role="button"],[role="slider"],canvas,svg', row).filter(function (el) {
        var r = el.getBoundingClientRect();
        return r.width >= 40 && r.height >= 28 && visible(el) && sideOf(r, frame, false) !== 'center';
      })[0];
      if (odd) add({ kind: 'other', side: sideOf(odd.getBoundingClientRect(), frame, true), text: '' }, odd.getBoundingClientRect());
    }

    found.sort(function (a, b) { return a.top - b.top; });
    var mains = found.filter(function (entry) { return entry.kind !== 'quote'; });
    if (!labels.length) {
      var isRepeat = function (text) { return mains.some(function (entry) { return repeats(text, entry.text || ''); }); };
      found = found.filter(function (entry) { return entry.kind !== 'quote' || !isRepeat(entry.text); });
      small = small.filter(function (item) { return item.reaction || !isRepeat(item.text); });
    } else {
      // The message itself may have been read as a quote, or not at all. The label still has its text.
      if (!mains.length) {
        mains = found.filter(function (entry) { return norm(entry.text) === norm(labels[0].text); }).slice(0, 1);
        if (mains.length) mains[0].kind = 'text';
        else if (labels[0].text) mains = [add({ kind: 'text', side: 'in', text: labels[0].text }, row.getBoundingClientRect())];
      }
      (labels.spare || []).forEach(function (label) {
        function matches(entry) { return !!entry.text && norm(entry.text) === norm(label.text); }
        if (labels.length >= mains.length || !mains.some(matches) || labels.some(function (other) { return norm(other.text) === norm(label.text); })) return;
        labels.push(label);
        found = found.filter(function (entry) { return entry.kind !== 'quote' || norm(entry.text) !== label.all; });
        small = small.filter(function (item) { return item.reaction || norm(item.text) !== label.all; });
      });
      var free = labels.slice();
      mains.forEach(function (entry, index) {
        var match = free.filter(function (label) { return entry.text && norm(label.text) === norm(entry.text); })[0] || (free.length ? free[0] : labels[labels.length - 1]);
        if (free.indexOf(match) >= 0) free.splice(free.indexOf(match), 1);
        entry.side = match.mine ? 'out' : 'in';
        entry.time = match.time;
        entry.labelled = true;
        // A sticker that is an ordinary picture is only told apart by its label.
        if (entry.kind === 'image' && STICKER.test(match.text || '') && entry.el) {
          var box = entry.el.getBoundingClientRect();
          entry.kind = 'sticker';
          entry.width = Math.round(box.width);
          entry.height = Math.round(box.height);
        }
        if (!match.mine) entry.sender = match.sender;
        if (entry.kind === 'note') entry.kind = 'text';
        if (entry.kind === 'other' && match.text) {
          entry.text = match.text.slice(0, 300);
          // Such as the thumbs-up, which is a drawing rather than an emoji picture.
          if (onlyEmoji(entry.text)) { entry.kind = 'text'; entry.size = Math.round(entry.bottom - entry.top); }
        }
      });
    }

    var heading = row.querySelector('h1,h2,h3,h4,h5,h6,[role="heading"]'), headingText = heading ? norm(heading.textContent) : '';
    var mine = /^(you (sent|replied|forwarded|unsent)\b|[你您](已|傳|回|轉|收回))/i.test(headingText);
    var isCaption = function (text) { return text.length <= 160 && /回覆了|回复了|replied to/i.test(text); };
    var caption = '', edited = false, firstTop = found.length ? found[0].top : Infinity, lastTop = found.length ? found[found.length - 1].top : 0, notes = [];
    small.forEach(function (item) {
      var target = found[found.length - 1];
      if (item.reaction) { if (target) target.reaction = ((target.reaction || '') + item.reaction).slice(0, 24); return; }
      if (!found.length) notes.push({ kind: item.side === 'center' ? 'date' : item.side === 'out' ? 'receipt' : 'note', side: item.side, text: item.text, top: item.r.top });
      else if (/^(已編輯|已编辑|edited)$/i.test(norm(item.text))) edited = true;
      else if (item.r.top < lastTop && isCaption(item.text)) caption = norm(item.text);
      else if (item.side === 'in' && item.r.top < firstTop && item.text.length <= 80) sender = norm(item.text);
      else if (item.side === 'center') notes.push({ kind: 'date', side: 'center', text: item.text, top: item.r.top });
      else if (item.side === 'out' && item.r.top > target.top && item.text.length <= 60) notes.push({ kind: 'receipt', side: 'out', text: item.text, top: item.r.top });
    });
    // Show what was replied to together with the reply.
    var quotes = found.filter(function (entry) { return entry.kind === 'quote'; });
    if (mains.length) {
      if (quotes.length) {
        mains[0].quote = quotes.map(function (entry) { return entry.text; }).join(' ').slice(0, 600);
        found = found.filter(function (entry) { return entry.kind !== 'quote'; });
      }
      caption = caption || (isCaption(headingText) ? headingText : '');
      if (caption) mains[0].caption = caption;
      if (edited) mains[0].edited = true;
    }
    return found.concat(notes).sort(function (a, b) { return a.top - b.top; }).map(function (entry, index) {
      if (mine && !entry.labelled && entry.side === 'in' && entry.kind !== 'quote') entry.side = 'out';
      entry.id = base + '.' + index;
      if (entry.side === 'in') { entry.sender = entry.sender || sender; entry.avatar = avatar; }
      if (entry.kind === 'text' && isRemoved(entry, entry.outlined)) entry.removed = true;
      delete entry.outlined;
      if (entry.el) partsById.set(entry.id, entry.el);
      delete entry.top; delete entry.bottom; delete entry.el; delete entry.labelled;
      return entry;
    });
  }
  // ---------- read receipts ----------
  // Facebook puts a tiny profile picture beside the last message each person has read.
  var SEEN_WORDS = /\bseen\b|已讀|已读|[看讀读][過过]|已查看/i;
  var SEEN = [
    /^seen by\s+(.+?)(?:\s+(?:at|on)\s+(.+))?$/i,
    /^已[讀读]\s*[：:]\s*(.+)$/,
    /^(?:已?由\s*)?(.+?)\s*(?:已?(?:在|於|于)\s*(.+?)\s*)?(?:已[讀读]|已?(?:[看讀读][過过]|查看))了?(?:(?:這則|这则)?(?:訊息|消息))?[。.]?$/
  ];
  function parseSeen(text) {
    var match = null;
    text = norm(text);
    if (!SEEN_WORDS.test(text)) return null;
    SEEN.some(function (pattern) { match = pattern.exec(text); return !!match; });
    return { name: match ? norm(match[1]).slice(0, 80) : '', time: match && match[2] ? norm(match[2]).slice(0, 40) : '' };
  }
  // The same profile picture has another address in each size, but keeps its file name.
  function fileOf(src) {
    if (!/^https:/.test(src)) return src;
    try { return new URL(src).pathname.split('/').pop(); } catch (e) { return ''; }
  }
  // Says who has read what. A picture counts when its description says so, or when it is this person's
  // own profile picture, far too small to belong to a message and on the side of my messages.
  function readReceipts(log, thread) {
    var frame = log.getBoundingClientRect(), faces = [];
    if (thread) {
      var link = threadLinks().filter(function (item) { return item.key === thread.key; })[0];
      faces = link ? all('img,image', link.link).filter(function (el) { return !isEmoji(el) && el.getBoundingClientRect().width >= 20; }) : [];
    }
    var face = faces.length === 1 ? fileOf(sourceOf(faces[0])) : '', found = [];
    all('img,image', log).forEach(function (el) {
      var r = el.getBoundingClientRect();
      if (r.width < 8 || r.width > 24 || Math.abs(r.width - r.height) > 2 || isEmoji(el) || !visible(el)) return;
      var seen = null;
      for (var node = el, depth = 0; node && node !== log && depth < 4 && !seen; node = node.parentElement, depth++) {
        if (node.getBoundingClientRect().height > 40) break;
        seen = ['alt', 'title', 'aria-label'].map(function (name) { return parseSeen(node.getAttribute(name)); }).filter(Boolean)[0];
      }
      var how = seen ? 'words' : '';
      if (!seen && thread && r.left > frame.left + frame.width / 2) {
        var words = norm(el.getAttribute('alt') || el.getAttribute('aria-label'));
        if ((words && words === thread.name) || (face && face === fileOf(sourceOf(el)))) { seen = { name: thread.name, time: '' }; how = 'picture'; }
      }
      if (seen) found.push({ el: el, name: seen.name, time: seen.time, how: how });
    });
    return found;
  }
  // Having read a later message means having read mine before it, so the mark goes on my last message up to there.
  function markSeen(v, out, ends, thread) {
    var rows = messageRows(v.log);
    readReceipts(v.log, thread).forEach(function (receipt) {
      var top = receipt.el.getBoundingClientRect().top, at = -1;
      rows.forEach(function (row, index) { if (row.contains(receipt.el)) at = index; });
      if (at < 0) rows.forEach(function (row, index) { if (row.getBoundingClientRect().top <= top) at = index; });
      for (var i = (at < 0 ? 0 : ends[at]) - 1; i >= 0; i--) {
        var entry = out[i];
        if (entry.kind === 'receipt' && SEEN_WORDS.test(entry.text)) return;      // Already said in words.
        if (entry.side !== 'out' || /^(receipt|note|date)$/.test(entry.kind)) continue;
        var names = entry.seen ? entry.seen.split('\n') : [];
        if (names.indexOf(receipt.name) >= 0) return;
        // One line for each person, so it stays plain text wherever messages are kept.
        entry.seen = names.concat(receipt.name).join('\n') || '\n';
        entry.seenAt = (entry.seenAt !== undefined ? entry.seenAt + '\n' : '') + receipt.time;
        return;
      }
    });
  }
  function messageRows(log) {
    var rows = all('[role="row"]', log);
    if (!rows.length) rows = all('[role="article"],[role="listitem"]', log);
    rows = rows.filter(function (row) {
      var parent = row.parentElement.closest('[role="row"],[role="article"],[role="listitem"]');
      return !parent || !log.contains(parent);
    });
    return rows.slice(-MAX_ROWS);
  }
  function readMessages(v, thread) {
    if (!v.log) return [];
    var frame = v.log.getBoundingClientRect(), out = [], ends = [];
    rowsById.clear(); partsById.clear();
    messageRows(v.log).forEach(function (row) {
      if (visible(row)) out.push.apply(out, readRow(row, frame));
      ends.push(out.length);
    });
    markSeen(v, out, ends, thread);
    return out;
  }

  // ---------- reporting ----------
  function track(v) {
    var key = activeKey();
    if (key !== current.key) {
      current = { key: key, since: Date.now(), oldComposer: lastComposer };
      [SETTLE, SETTLE_SAME_COMPOSER, LOADING_LIMIT].forEach(function (delay) { setTimeout(scanSoon, delay + 20); });
    }
    if (v.composer && Date.now() - current.since >= SETTLE) lastComposer = v.composer;
    return key;
  }
  function settled(v) {
    var age = Date.now() - current.since;
    return age >= SETTLE && (v.composer !== current.oldComposer || age >= SETTLE_SAME_COMPOSER);
  }
  function listedName(key) {
    var item = threadLinks().filter(function (entry) { return entry.key === key; })[0];
    var thread = item && readThread(item);
    return thread ? thread.name : '';
  }
  function scan() {
    if (!document.body) return;
    if (paused) {
      report({ type: 'page', page: pageKind(!!document.querySelector('a[href*="/messages/t/"],a[href*="/messages/e2ee/t/"]')) });
      return;
    }
    var v = view(), key = track(v), waiting = settled(v) ? staged(v) : null, reply = replyState(v);
    var threads = threadLinks().map(readThread).filter(Boolean);
    var page = pageKind(threads.length > 0);
    var thread = threads.filter(function (item) { return item.key === key; })[0];
    var matches = !!thread && headerNames(v).indexOf(thread.name) >= 0;
    // The address can change before the pane does. Hold messages back until the title agrees,
    // so one chat's messages never appear under another chat's name.
    var wait = !!key && Date.now() - current.since < LOADING_LIMIT && !(matches && settled(v));
    var messages = act && act.key === key && act.messages ? act.messages : key && !wait ? readMessages(v, matches ? thread : null) : [];
    report({
      type: 'snapshot', page: page, active: key, name: thread ? thread.name : '',
      verified: !!key && !wait && matches && !!v.composer && settled(v), loading: wait,
      attention: (page === 'messages' || page === 'loading') && !!blockingDialog(v), staged: waiting === true && !reply && !editing, reply: reply, quick: v.composer ? quickEmoji(v).emoji : '', grow: !!v.composer && quickEmoji(v).grow,
      presence: matches && !wait ? presenceOf(v, thread.name) : null, edit: editState(v),
      threads: threads, messages: messages
    });
  }
  function report(message) {
    if (message.type === 'snapshot') shownMessages = message.messages;
    var text = JSON.stringify(message);
    if (text === lastSent) return;
    lastSent = text;
    bridge.postMessage(message);
  }
  function schedule() {
    if (timer) return;
    timer = setTimeout(function () { timer = 0; scan(); }, 300);
  }
  // A waiting time has ended. Look now instead of after the usual pause for changes to settle.
  function scanSoon() {
    if (timer) { clearTimeout(timer); timer = 0; }
    scan();
  }

  // ---------- message actions ----------
  var ACTIONS = {
    more: /(^|\s)more(\s|$)|更多/i, react: /react|心情|回應|表情/i,
    reply: /^(reply|回覆|回复)/i, forward: /^(forward|share|轉寄|分享|转发)/i
  };
  var EDIT = /^(edit|編輯|编辑)/i, CANCEL = /^(cancel|close|not now|no$|back|取消|關閉|关闭|返回|不用了|稍後|否$)/i;
  var REACTION_NAMES = { '❤': /love|heart|大心|愛心/i, '😆': /haha|哈/i, '😮': /wow|哇/i, '😢': /sad|嗚|難過/i, '😠': /angry|怒|生氣/i, '👍': /\blike\b|讚/i };
  function signature(entry) {
    return [entry.kind, entry.side, entry.text || '', entry.time || '', entry.quote || '', entry.src || '', entry.url || '',
      entry.picture ? entry.picture.ref || entry.picture.src || '' : ''].join('\u0001');
  }
  // Facebook can reuse a row for another message. Read it again, and accept it only if nothing differs.
  function sameMessage(id, want) {
    var v = view(), row = rowsById.get(String(id).split('.')[0]);
    if (!row || !row.isConnected || !v.log || !v.log.contains(row)) return null;
    var entry = readRow(row, v.log.getBoundingClientRect()).filter(function (item) { return item.id === id; })[0];
    if (!entry || signature(entry) !== want) return null;
    var el = partsById.get(id);
    return { row: row, el: el && el.isConnected && row.contains(el) ? el : row };
  }
  function sameChat() {
    return !!act && activeKey() === act.key && listedName(act.key) === act.name && headerNames(view()).indexOf(act.name) >= 0;
  }
  function pointIn(el, root) {
    if (!el || !visible(el)) return '';
    var r = el.getBoundingClientRect();
    var left = Math.max(0, r.left), top = Math.max(0, r.top), right = Math.min(innerWidth, r.right), bottom = Math.min(innerHeight, r.bottom);
    if (right - left < 4 || bottom - top < 4) return '';
    var x = Math.round((left + right) / 2), y = Math.round((top + bottom) / 2), hit = document.elementFromPoint(x, y);
    return hit && (el.contains(hit) || hit.contains(el) || (root && root.contains(hit))) ? x + ',' + y : '';
  }
  // Buttons that appeared next to the message because the mouse is over it, farthest from the message first.
  function toolbar() {
    var v = view();
    if (!act || !act.before || !v.log) return [];
    var row = act.row.getBoundingClientRect(), target = act.el.getBoundingClientRect(), middle = target.left + target.width / 2;
    function far(el) { var r = el.getBoundingClientRect(); return Math.abs(r.left + r.width / 2 - middle); }
    return innermost(all('[role="button"],button', v.log).filter(function (el) {
      if (act.before.has(el) || !visible(el)) return false;
      var r = el.getBoundingClientRect(), y = r.top + r.height / 2;
      return y >= row.top - 8 && y <= row.bottom + 8 && r.width >= 14 && r.width <= 64 && r.height >= 14 && r.height <= 64;
    })).sort(function (a, b) { return far(b) - far(a); });
  }
  function toolbarButton(name) {
    var list = toolbar(), named = list.filter(function (el) { return ACTIONS[name].test(labelOf(el)); });
    if (named.length) return named.length === 1 ? named[0] : null;
    if (list.some(function (el) { return Object.keys(ACTIONS).some(function (key) { return ACTIONS[key].test(labelOf(el)); }); })) return null;
    // Without any labels: the menu is farthest from the message, then the reactions.
    if (name === 'more') {
      var menus = list.filter(function (el) { return el.getAttribute('aria-haspopup') === 'menu'; });
      return menus.length === 1 ? menus[0] : list.length >= 2 && list.length <= 4 ? list[0] : null;
    }
    return name === 'react' && list.length === 3 ? list[1] : null;
  }
  function menuEntries(layer) {
    var list = all('[role="menuitem"],[role="menuitemradio"],[role="menuitemcheckbox"]', layer);
    if (!list.length) list = all('[role="button"],button', layer);
    return innermost(list).filter(visible).map(function (el) { return { el: el, text: norm(textOf(el)) }; })
      .filter(function (item) { return item.text && item.text.length <= 60; }).slice(0, 12);
  }
  function plainEmoji(text) { return String(text || '').replace(/\uFE0F/g, ''); }
  function reactionsIn(layer) {
    var list = innermost(all('[role="button"],[role="menuitem"],[role="menuitemradio"],[role="option"],[role="radio"],button', layer).filter(visible));
    if (!list.length) list = all('img', layer).filter(function (img) { return isEmoji(img) && visible(img); });
    return list.map(function (el) {
      var label = norm(el.getAttribute('aria-label') || ''), match = EMOJI_TEXT.exec(el.tagName === 'IMG' ? el.alt : textOf(el)) || EMOJI_TEXT.exec(label);
      var named = match ? '' : Object.keys(REACTION_NAMES).filter(function (emoji) { return REACTION_NAMES[emoji].test(label); })[0];
      return { el: el, emoji: plainEmoji(match ? match[0] : named) };
    }).filter(function (item) { return item.emoji; });
  }

  // Reads a simple question: some text, one set of choices and a few buttons. Anything else returns null.
  function readDialog(root) {
    if (!root || busyIn(root)) return null;
    if (all('input:not([type="radio"]),textarea,select,[contenteditable="true"],[role="textbox"],[role="combobox"],[role="checkbox"],[role="listbox"],[role="tab"],iframe,video', root).some(visible)) return null;
    var radios = all('[role="radio"]', root).filter(visible);
    if (!radios.length) radios = all('input[type="radio"]', root);
    var choices = radios.map(function (el) {
      var box = el;
      while (box !== root && !leaves(box).length) {
        var parent = box.parentElement;
        if (radios.some(function (other) { return other !== el && parent.contains(other); })) break;
        box = parent;
      }
      var lines = leaves(box).map(function (leaf) { return norm(textOf(leaf)); }).filter(Boolean);
      return { el: el, box: box, title: (lines[0] || norm(el.getAttribute('aria-label') || '')).slice(0, 200), text: lines.slice(1).join(' ').slice(0, 600), checked: el.getAttribute('aria-checked') === 'true' || el.checked === true };
    });
    function inChoice(el) { return choices.some(function (choice) { return choice.box.contains(el); }); }
    var buttons = innermost(all('[role="button"],button', root)).filter(function (el) { return visible(el) && !inChoice(el); }).map(function (el) {
      var text = norm(textOf(el)), label = norm(el.getAttribute('aria-label') || '');
      return { el: el, text: text, close: !text && CANCEL.test(label), cancel: CANCEL.test(text), off: el.getAttribute('aria-disabled') === 'true' || el.disabled === true };
    });
    var close = buttons.filter(function (button) { return button.close; })[0] || null;
    var answers = buttons.filter(function (button) { return button.text; });
    if (buttons.length !== answers.length + (close ? 1 : 0) || !answers.length || answers.length > 4 || choices.length > 5 || choices.length === 1 ||
      choices.some(function (choice) { return !choice.title; }) || answers.some(function (button) { return button.text.length > 40; }) ||
      !answers.some(function (button) { return !button.cancel; })) return null;
    var heading = all('h1,h2,h3,[role="heading"]', root).filter(visible)[0] || null;
    var texts = leaves(root).filter(function (el) {
      return !inChoice(el) && !el.closest('[role="button"],button') && !(heading && (heading.contains(el) || el.contains(heading)));
    }).map(function (el) { return norm(textOf(el)); }).filter(Boolean);
    var title = heading ? norm(textOf(heading)) : texts.shift() || '';
    if (texts.length > 6 || !title || title.length > 200 || texts.some(function (text) { return text.length > 800; })) return null;
    var result = {
      title: title, texts: texts,
      choices: choices.map(function (choice) { return { title: choice.title, text: choice.text, checked: choice.checked }; }),
      buttons: answers.map(function (button) { return { text: button.text, cancel: button.cancel }; })
    };
    result.signature = JSON.stringify([title, texts, result.choices.map(function (choice) { return [choice.title, choice.text]; }), result.buttons]);
    return { result: result, choices: choices, buttons: answers, close: close };
  }
  function openDialog() { return blockingDialog(view()); }
  function chosen(dialog) {
    var on = dialog.choices.filter(function (choice) { return choice.checked; });
    return on.length === 1 ? dialog.choices.indexOf(on[0]) : -1;
  }

  // ---------- editing a sent message ----------
  // Editing needs its own notice above the editor. Without it, Enter would send a new message instead.
  function editShown(v) {
    var now = v.composer && editing && editing.key === activeKey() ? measure(v) : null;
    return !!now && editing.bar.every(function (text) { return now.texts.indexOf(text) >= 0; });
  }
  function editState(v) {
    if (!editing) return null;
    if (editing.key === activeKey()) {
      if (!v.composer || editShown(v)) { editing.missing = 0; return editing.text; }
      editing.missing = editing.missing || Date.now();
      if (Date.now() - editing.missing < 700) { setTimeout(schedule, 750); return editing.text; }
    }
    editing = null;
    return null;
  }

  // ---------- inline panels: where a part of the page is, so the window can show only that part ----------
  // Facebook's popups have no common markup. Compare what is on top before and after the click.
  function hits(center) {
    var out = [], x, y;
    function look(left, top) {
      if (left > 0 && top > 0 && left < innerWidth && top < innerHeight) out.push({ y: top, el: document.elementFromPoint(left, top) });
    }
    if (center) {
      for (y = center.y - 360; y <= center.y + 360; y += 24) for (x = center.x - 360; x <= center.x + 360; x += 24) look(x, y);
    } else {
      for (y = 0.05; y < 1; y += 0.1) for (x = 0.04; x < 1; x += 0.08) look(innerWidth * x, innerHeight * y);
    }
    return out;
  }
  function layerAt(v, el, mark) {
    var layer = null;
    for (var node = el; node && node !== document.body && node !== document.documentElement; node = node.parentElement) {
      if ((v.main && node.contains(v.main)) || (v.log && node.contains(v.log)) || (v.composer && node.contains(v.composer))) break;
      var r = node.getBoundingClientRect();
      if (r.width >= (mark.minWidth || 120) && r.height >= (mark.minHeight || 80) && (r.width < innerWidth * 0.9 || r.height < innerHeight * 0.9)) layer = node;
    }
    return layer;
  }
  function newLayer(v, mark) {
    var named = floating().filter(function (el) {
      var r = el.getBoundingClientRect();
      return !mark.before.has(el) && el.getAttribute('role') !== 'tooltip' && r.width >= (mark.minWidth || 120) && r.height >= (mark.minHeight || 80);
    }).sort(function (a, b) { return area(b) - area(a); })[0];
    if (named) { mark.how = 'role'; return named; }
    var old = mark.hits.map(function (hit) { return hit.el; }), votes = new Map(), best = null;
    hits(mark.center).forEach(function (hit) {
      if (!hit.el || old.indexOf(hit.el) >= 0 || (v.log && v.log.contains(hit.el))) return;
      var layer = layerAt(v, hit.el, mark);
      // Something that was already on screen and only changed is not a popup.
      if (!layer || old.some(function (el) { return el && el.isConnected && layer.contains(el); })) return;
      votes.set(layer, (votes.get(layer) || 0) + 1);
    });
    votes.forEach(function (count, layer) { if (count >= 2 && (!best || count > votes.get(best))) best = layer; });
    if (best) mark.how = 'screen';
    return best;
  }
  function layerShown() { return !!panel && !!panel.layer && visible(panel.layer); }
  function recording(v) {
    if (!v.composer) return true;
    var now = measure(v);
    return !!now && now.texts.some(function (text) { return /^\d{1,2}:\d{2}$/.test(text); });
  }
  function voiceBox(v) {
    if (v.composer) return writingBox(v);
    var log = logBox(v), main = v.main && v.main.getBoundingClientRect();
    return log && main.bottom - log.bottom >= 36 && main.bottom - log.bottom <= 260
      ? { left: log.left, top: log.bottom, right: log.right, bottom: main.bottom } : panel.lastBox;
  }
  function union(list) {
    return list.reduce(function (a, b) {
      return { left: Math.min(a.left, b.left), top: Math.min(a.top, b.top), right: Math.max(a.right, b.right), bottom: Math.max(a.bottom, b.bottom) };
    });
  }
  function dialogBox(v) {
    var dialog = blockingDialog(v);
    if (!dialog) return null;
    var r = dialog.getBoundingClientRect();
    if (r.width < innerWidth * 0.9 || r.height < innerHeight * 0.9) return r;
    // The role can be on a full-page wrapper. Use the largest painted card inside it.
    var card = all('div', dialog).filter(function (el) {
      var b = el.getBoundingClientRect(), style = getComputedStyle(el);
      return b.width >= 200 && b.height >= 100 && b.width < innerWidth * 0.9 && visible(el) && !/^(transparent|rgba\(.*, 0\))$/.test(style.backgroundColor);
    }).sort(function (a, b) { return area(b) - area(a); })[0];
    return (card || dialog).getBoundingClientRect();
  }
  function headerBox(v) {
    if (!v.main || !v.log) return null;
    var main = v.main.getBoundingClientRect(), log = logBox(v), height = log.top - main.top;
    return { left: log.left, top: main.top, right: Math.max(log.right, log.left + 240), bottom: main.top + (height >= 40 && height <= 160 ? height : 64) };
  }
  function listBox(v) {
    if (!v.main) return null;
    var main = v.main.getBoundingClientRect();
    var side = all('[role="navigation"]').filter(function (el) {
      var r = el.getBoundingClientRect();
      return visible(el) && r.width >= 200 && r.right <= main.left + 24 && r.height >= innerHeight * 0.5;
    }).sort(function (a, b) { return area(b) - area(a); })[0];
    if (side) return side.getBoundingClientRect();
    var links = threadLinks().map(function (item) { return item.link.getBoundingClientRect(); });
    return links.length && main.left >= 200 ? { left: union(links).left, top: main.top, right: main.left, bottom: main.bottom } : null;
  }
  function messageBox(v, id) {
    var row = rowsById.get(String(id).split('.')[0]);
    if (!row || !row.isConnected || !v.log) return null;
    var r = row.getBoundingClientRect(), log = logBox(v);
    var box = { left: Math.max(r.left, log.left), top: Math.max(r.top - 1, log.top), right: Math.min(r.right, log.right), bottom: Math.min(r.bottom + 1, log.bottom) };
    return box.bottom - box.top >= 16 ? box : null;
  }
  function panelBox(v) {
    if (panel.key !== activeKey() && panel.kind !== 'list' && panel.kind !== 'dialog') return null;
    if (panel.kind === 'dialog') return dialogBox(v);
    if (panel.kind === 'tools') return writingBox(v);
    if (panel.kind === 'voice') return (panel.lastBox = voiceBox(v));
    if (panel.kind === 'chat') return v.main && v.main.getBoundingClientRect();
    if (panel.kind === 'picker') {
      var layer = newLayer(v, panel);
      if (layer) { panel.layer = layer; panel.shown = true; lastTool = panel.tool + ' button by ' + panel.found + ', popup by ' + panel.how; }
      return layerShown() ? panel.layer.getBoundingClientRect() : null;
    }
    if (panel.kind === 'header') return headerBox(v);
    if (panel.kind === 'list') return listBox(v);
    return panel.kind === 'message' ? messageBox(v, panel.id) : null;
  }
  function updatePanel() {
    if (!panel) return;
    var v = view(), box = panelBox(v), now = Date.now();
    if (panel.kind === 'voice') {
      // Stay open for as long as anything is being recorded or waits to be sent.
      if (recording(v)) { panel.started = true; panel.idle = 0; }
      else if (panel.started) {
        panel.idle = panel.idle || now;
        if (now - panel.idle > 700) { endPanel(); return; }
      }
    } else if (panel.kind === 'picker' && !panel.shown) {
      if (now - panel.since < 2500) return;
      // Unknown popup: show the whole chat area, so it can be used anyway.
      lastTool = panel.tool + ' button by ' + panel.found + ', popup not recognized';
      bridge.postMessage({ type: 'panel', kind: 'picker', become: 'chat' });
      panel.kind = 'chat';
      box = panelBox(v);
    }
    if (box) panel.seen = now;
    else if (now - panel.seen > (panel.kind === 'dialog' || panel.kind === 'picker' ? 350 : 1500)) { endPanel(); return; }
    else return;
    var extra = floating().filter(function (el) {
      if (panel.kind !== 'picker') return true;
      return el.getAttribute('role') !== 'tooltip' && !panel.before.has(el) && !panel.layer.contains(el) && !el.contains(panel.layer);
    });
    var boxes = [box].concat(extra.map(function (el) { return el.getBoundingClientRect(); })).map(function (r) {
      var left = Math.max(0, r.left), top = Math.max(0, r.top);
      return [left, top, Math.min(innerWidth, r.right) - left, Math.min(innerHeight, r.bottom) - top].map(function (n) { return Math.round(n * devicePixelRatio); });
    }).filter(function (r) { return r[2] > 0 && r[3] > 0; });
    var started = false;
    if (panel.kind === 'message' && staged(v) === true) {
      var texts = previewTexts(v);
      started = JSON.stringify(texts) !== panel.replyBefore;
      if (started) replying = { key: activeKey(), texts: texts };
    }
    var size = [Math.round(innerWidth * devicePixelRatio), Math.round(innerHeight * devicePixelRatio)];
    var message = { type: 'panel', kind: panel.kind, boxes: boxes, size: size, reply: started }, text = JSON.stringify(message);
    if (text === panel.last) return;
    panel.last = text;
    bridge.postMessage(message);
  }
  function endPanel() {
    bridge.postMessage({ type: 'panel', kind: panel.kind, closed: true });
    stopPanel();
  }
  function startPanel(kind, id) {
    stopPanel();
    var v = view(), now = Date.now();
    panel = {
      kind: kind, id: id, key: activeKey(), since: now, seen: now, last: '', hits: [], before: new Set(),
      replyBefore: staged(v) === true ? JSON.stringify(previewTexts(v)) : '', timer: setInterval(updatePanel, 120)
    };
  }
  function stopPanel() {
    if (panel) clearInterval(panel.timer);
    panel = null;
  }

  // ---------- user actions forwarded by the window ----------
  function check(key, name) {
    if (!key || activeKey() !== key) return 'thread';
    var v = view();
    if (blockingDialog(v)) return 'dialog';
    track(v);
    if (!v.composer) return 'composer';
    // Address, conversation list and open chat title must all name the same recipient.
    if (!name || listedName(key) !== name || headerNames(v).indexOf(name) < 0) return 'recipient';
    if (!settled(v)) return 'busy';
    return 'ok';
  }
  function focused(composer) { return document.activeElement === composer || composer.contains(document.activeElement); }
  var actions = {
    open: function (key) {
      var item = threadLinks().filter(function (entry) { return entry.key === key; })[0];
      if (!item) return 'missing';
      item.link.click();
      schedule();
      return 'ok';
    },
    more: function () {
      var items = threadLinks(), box = items.length ? scroller(items[items.length - 1].link) : null;
      if (box) box.scrollTop = box.scrollHeight;
      return box ? 'ok' : 'missing';
    },
    older: function (key) {
      var v = view(), box = v.log && activeKey() === key ? scroller(v.log) || scroller(messageRows(v.log)[0]) : null;
      if (box) box.scrollTop = box.scrollTop <= 0 ? box.scrollTop - box.scrollHeight : 0;
      return box ? 'ok' : 'missing';
    },
    begin: function (key, name, withFiles, reply) {
      var result = check(key, name);
      if (result !== 'ok') return result;
      var v = view(), composer = v.composer;
      if (textOf(composer)) return 'draft';   // Never mix with something typed in the official page.
      if (withFiles && !filesShown(v)) return 'attach';
      if (!withFiles) {
        if (reply && !replyState(v)) return 'replyGone';   // Never send a reply as an ordinary message,
        if (!reply && staged(v)) return 'staged';          // or an ordinary message as a reply.
      }
      composer.focus();
      var selection = getSelection();
      selection.selectAllChildren(composer);
      selection.collapseToEnd();
      return focused(composer) ? 'ok' : 'focus';
    },
    verify: function (key, name, text) {
      var result = check(key, name);
      if (result !== 'ok') return result;
      var composer = view().composer;
      if (!focused(composer)) return 'focus';
      // With a mention or emoji menu open, Enter would pick an entry instead of sending.
      if (composer.getAttribute('aria-activedescendant') || all('[role="listbox"]').some(visible)) return 'suggestion';
      var typed = textOf(composer);
      if (!typed) return 'content';
      var wanted = letters(text);
      return !wanted || letters(typed) === wanted || letters(typed) === letters(withoutEmoticons(text)) ? 'ok' : 'content';
    },
    // Marks the page's own file field. Without one, uses a temporary field and pastes its files instead.
    prepareFiles: function (key, name, count, reply) {
      var result = check(key, name);
      if (result !== 'ok') return result;
      var v = view(), footer = footerOf(v);
      if (textOf(v.composer)) return 'draft';
      if (reply && !replyState(v)) return 'replyGone';
      if (!reply && staged(v)) return 'staged';
      function fields(root) {
        return all('input[type="file"]', root).filter(function (input) {
          return !input.disabled && (count === 1 || input.multiple) && !input.closest('[role="dialog"]');
        });
      }
      releaseInput();
      var found = fields(footer), many = found.filter(function (input) { return input.multiple; });
      if (found.length > 1 && many.length) found = many;
      attach = { composer: v.composer, before: measure(v), known: new Set(measure(v).list), own: null, readyAt: 0 };
      var input = found.length === 1 ? found[0] : null;
      if (!input) {
        input = attach.own = document.createElement('input');
        input.type = 'file';
        input.multiple = true;
        input.style.display = 'none';
        document.documentElement.appendChild(input);
      }
      input.setAttribute('data-messenger-window-files', '');
      return 'ok';
    },
    stageFiles: function (key, name, count) {
      var result = check(key, name), own = attach && attach.own;
      if (result === 'ok' && (!attach || view().composer !== attach.composer)) result = 'busy';
      if (result === 'ok' && own) {
        if (own.files.length !== count) result = 'attach';
        else {
          var data = new DataTransfer();
          Array.prototype.forEach.call(own.files, function (item) { data.items.add(item); });
          attach.composer.focus();
          attach.composer.dispatchEvent(new ClipboardEvent('paste', { clipboardData: data, bubbles: true, cancelable: true }));
        }
      }
      releaseInput();
      return result;
    },
    filesReady: function (key, name) {
      var result = check(key, name);
      if (result !== 'ok') return result;
      var v = view();
      if (!filesShown(v) || busyIn(footerOf(v))) { attach.readyAt = 0; return 'wait'; }
      if (!attach.readyAt) attach.readyAt = Date.now();
      return Date.now() - attach.readyAt >= 500 ? 'ok' : 'wait';
    },
    verifyFiles: function (key, name, withText) {
      var result = check(key, name);
      if (result !== 'ok') return result;
      var v = view();
      if (!focused(v.composer)) return 'focus';
      if (v.composer.getAttribute('aria-activedescendant') || all('[role="listbox"]').some(visible)) return 'suggestion';
      if (!withText && textOf(v.composer)) return 'content';
      return filesShown(v) ? 'ok' : 'attach';
    },
    filesSent: function (key) {
      if (activeKey() !== key) return 'thread';
      var v = view(), now = measure(v);
      return attach && now && v.composer && !textOf(v.composer) && now.height <= attach.before.height + 8 && !filesShown(v) ? 'ok' : 'wait';
    },
    // Takes back files this window added. Only uses remove buttons that appeared with them.
    removeFiles: function () {
      var v = view();
      releaseInput();
      if (!attach || v.composer !== attach.composer) return 'missing';
      if (!filesShown(v)) return 'ok';
      var remove = measure(v).list.filter(function (button) {
        return !attach.known.has(button) && /^(remove|delete|移除|刪除)/i.test(norm(button.getAttribute('aria-label') || button.textContent));
      })[0];
      if (!remove) return 'missing';
      remove.click();
      return 'wait';
    },
    uploading: function () { return busyIn(view().main) ? 'ok' : 'none'; },
    panel: function (kind, id) {
      stopPanel();
      if (!kind) return 'ok';
      if (kind === 'message') {
        var row = rowsById.get(String(id).split('.')[0]);
        if (!row || !row.isConnected) return 'missing';
        row.scrollIntoView({ block: 'center' });
      }
      startPanel(kind, id);
      updatePanel();
      return 'ok';
    },
    floating: function () {
      return layerShown() || floating().some(function (el) { return el.getAttribute('role') !== 'tooltip'; }) ? 'ok' : 'none';
    },
    // Finds a toolbar button, remembers what is on screen, and returns where to click.
    // A sticker or GIF is sent as soon as it is chosen, so the recipient is checked first.
    tool: function (name, key, person) {
      if (!Object.prototype.hasOwnProperty.call(TOOLS, name)) return 'missing';
      var result = check(key, person);
      if (result !== 'ok') return result;
      var found = toolButton(view(), name);
      lastTool = name + ' button ' + (found ? 'by ' + found.how : 'not found');
      if (!found) return 'missing';
      startPanel(name === 'voice' ? 'voice' : 'picker', '');
      panel.tool = name; panel.found = found.how; panel.button = found.el;
      panel.before = new Set(floating()); panel.hits = hits();
      return actions.toolPoint();
    },
    toolPoint: function () {
      if (!panel || !panel.button || !visible(panel.button)) return 'missing';
      var r = panel.button.getBoundingClientRect(), x = Math.round(r.left + r.width / 2), y = Math.round(r.top + r.height / 2);
      var top = document.elementFromPoint(x, y);
      return top && (panel.button.contains(top) || top.contains(panel.button)) ? x + ',' + y : 'missing';
    },
    repeatPanel: function () { if (panel) { panel.last = ''; updatePanel(); } return 'ok'; },
    // ---- message menu ----
    aim: function (key, name, id, want) {
      act = null;
      var result = check(key, name);
      if (result !== 'ok') return result;
      var found = sameMessage(id, want);
      if (!found) return 'messageChanged';
      var v = view(), box = scroller(v.log);
      act = {
        key: key, name: name, id: id, want: want, row: found.row, el: found.el, scroll: box,
        bottom: box ? box.scrollHeight - box.scrollTop : 0, messages: shownMessages, reply: staged(v) === true ? JSON.stringify(previewTexts(v)) : ''
      };
      found.el.scrollIntoView({ block: 'center', inline: 'nearest' });
      lastAction = 'aimed';
      return 'ok';
    },
    // Where to put the mouse. Also remembers which buttons were there before.
    aimPoint: function () {
      var v = view();
      if (!act || !v.log || !act.el.isConnected) return 'messageChanged';
      act.before = new Set(all('[role="button"],button', v.log).filter(visible));
      return pointIn(act.el, act.row) || 'wait';
    },
    toolbarPoint: function (name) {
      if (!act || !Object.prototype.hasOwnProperty.call(ACTIONS, name)) return 'failed';
      var button = toolbarButton(name), point = pointIn(button);
      if (!point) return 'wait';
      var at = point.split(',');
      act.layer = null;
      act.mark = { before: new Set(floating()), center: { x: +at[0], y: +at[1] }, minWidth: 60, minHeight: 30 };
      act.mark.hits = hits(act.mark.center);
      lastAction = name + ' button found, ' + toolbar().length + ' buttons';
      return point;
    },
    toolbarItems: function () {
      return JSON.stringify(Object.keys(ACTIONS).filter(function (name) { return name !== 'more' && !!toolbarButton(name); }));
    },
    menuItems: function () {
      if (!act || !act.mark) return 'failed';
      act.layer = newLayer(view(), act.mark) || act.layer;
      var items = act.layer && visible(act.layer) ? menuEntries(act.layer) : [];
      if (!items.length) return 'wait';
      lastAction = 'menu by ' + act.mark.how + ', ' + items.length + ' items';
      return JSON.stringify(items.map(function (item) { return item.text; }));
    },
    // Everything is checked again right before the click that acts on the message.
    menuPick: function (text) {
      if (!act) return 'failed';
      var result = check(act.key, act.name);
      if (result !== 'ok') return result;
      if (!act.layer || !visible(act.layer)) return 'closed';
      if (!sameMessage(act.id, act.want)) return 'messageChanged';
      var same = menuEntries(act.layer).filter(function (item) { return item.text === text; });
      act.picked = text;
      return same.length === 1 ? pointIn(same[0].el) || 'menuChanged' : 'menuChanged';
    },
    toolPicked: function (name) {
      if (!act) return 'failed';
      var result = check(act.key, act.name);
      if (result !== 'ok') return result;
      if (!sameMessage(act.id, act.want)) return 'messageChanged';
      act.picked = name;
      return 'ok';
    },
    menuAfter: function () {
      if (!act) return 'failed';
      var v = view(), dialog = blockingDialog(v);
      if (dialog) {
        var read = readDialog(dialog);
        lastAction = read ? 'question with ' + read.choices.length + ' choices, ' + read.buttons.length + ' buttons' : 'other dialog';
        return read ? JSON.stringify(read.result) : 'complex';
      }
      if (v.composer && EDIT.test(act.picked || '')) {
        var now = measure(v), base = baseOf(), text = textOf(v.composer), wanted = act.want.split('\u0001')[2];
        var bar = now && base ? now.texts.filter(function (value) { return value && base.texts.indexOf(value) < 0; }) : [];
        if (text && norm(text) === norm(wanted)) {
          // Without a notice there is no way to tell editing from writing a new message.
          if (!bar.length) return 'wait';
          editing = { key: act.key, text: text, last: text, bar: bar.slice(0, 3) };
          lastAction = 'editing';
          schedule();
          return 'edit';
        }
        return 'wait';
      }
      if (staged(v) === true && JSON.stringify(previewTexts(v)) !== act.reply) {
        replying = { key: act.key, texts: previewTexts(v) };
        lastAction = 'replying';
        schedule();
        return 'reply';
      }
      return act.layer && visible(act.layer) ? 'wait' : 'done';
    },
    menuShown: function () { return act && act.layer && visible(act.layer) ? 'ok' : 'none'; },
    reactPoint: function (emoji) {
      if (!act || !act.mark) return 'failed';
      act.layer = newLayer(view(), act.mark) || act.layer;
      var list = act.layer && visible(act.layer) ? reactionsIn(act.layer) : [];
      if (!list.length) return 'wait';
      var result = check(act.key, act.name);
      if (result !== 'ok') return result;
      if (!sameMessage(act.id, act.want)) return 'messageChanged';
      var same = list.filter(function (item) { return item.emoji === plainEmoji(emoji); });
      lastAction = 'reactions by ' + act.mark.how + ', ' + list.length + ' found';
      return same.length ? pointIn(same[0].el) || 'wait' : JSON.stringify(list.map(function (item) { return item.emoji; }).slice(0, 8));
    },
    actDone: function () {
      // Go back to where the page was, so new messages are still seen at the bottom.
      if (act && act.scroll && act.scroll.isConnected) act.scroll.scrollTop = act.scroll.scrollHeight - act.bottom;
      act = null;
      schedule();
      return 'ok';
    },

    // ---- simple questions, such as who to remove a message for ----
    dialogChoice: function (wanted) {
      var dialog = readDialog(openDialog());
      return dialog && dialog.result.signature === wanted && sameChat() ? String(chosen(dialog)) : 'dialogChanged';
    },
    // For a button, the choice must also still be the one that was confirmed.
    dialogPoint: function (wanted, what, index, choice) {
      var dialog = readDialog(openDialog()), target = null;
      if (!dialog || dialog.result.signature !== wanted || !sameChat()) return 'dialogChanged';
      if (what === 'choice') target = dialog.choices[index] && (pointIn(dialog.choices[index].el) ? dialog.choices[index].el : dialog.choices[index].box);
      else if (what === 'button') {
        var button = dialog.buttons[index];
        if (!button || (dialog.choices.length && chosen(dialog) !== choice)) return 'dialogChanged';
        if (button.off) return 'wait';
        target = button.el;
      } else if (what === 'cancel') {
        var cancel = dialog.buttons.filter(function (item) { return item.cancel; })[0] || dialog.close;
        if (!cancel) return 'none';
        target = cancel.el;
      }
      return pointIn(target) || 'dialogChanged';
    },
    dialogAfter: function (wanted) {
      var root = openDialog();
      if (!root) return 'closed';
      var dialog = readDialog(root);
      return !dialog ? 'complex' : dialog.result.signature === wanted ? 'same' : JSON.stringify(dialog.result);
    },

    // ---- editing ----
    editBegin: function (key, name) {
      var result = check(key, name);
      if (result !== 'ok') return result;
      var v = view();
      if (!editing || editing.key !== key || !editShown(v) || textOf(v.composer) !== editing.last) return 'editGone';
      v.composer.focus();
      return focused(v.composer) ? 'ok' : 'focus';
    },
    // Right before Enter: still editing, and the text is the new one.
    editVerify: function (key, name, text) {
      if (!editing || !editShown(view())) return 'editGone';
      return actions.verify(key, name, text);
    },
    editNote: function () {
      var v = view();
      if (editing && v.composer) editing.last = textOf(v.composer);
      return 'ok';
    },
    editDone: function () {
      var v = view();
      if (!v.composer) return 'wait';
      if (textOf(v.composer) || (editing && editShown(v))) return 'wait';
      editing = null;
      schedule();
      return 'ok';
    },
    editCancelPoint: function () {
      var v = view(), now = v.composer && measure(v), base = baseOf();
      if (!editing || !now || !base || !editShown(v)) return 'none';
      var top = v.composer.getBoundingClientRect().top;
      var fresh = innermost(now.list.filter(function (el) { return base.list.indexOf(el) < 0; }));
      var named = fresh.filter(function (el) { return /cancel|close|dismiss|取消|關閉|关闭/i.test(labelOf(el)); });
      var above = fresh.filter(function (el) { return el.getBoundingClientRect().bottom <= top + 4; });
      return pointIn(named.length === 1 ? named[0] : above.length === 1 ? above[0] : null) || 'none';
    },
    // After cancelling, its text can stay behind. Only that exact text may be removed.
    editLeft: function (key) {
      var v = view();
      if (!editing || !v.composer || activeKey() !== key || editShown(v)) return 'none';
      if (!textOf(v.composer)) return 'empty';
      if (textOf(v.composer) !== editing.last) return 'none';
      v.composer.focus();
      return focused(v.composer) ? 'ok' : 'none';
    },

    // ---- holding the quick emoji ----
    holdPoint: function (key, name, reply) {
      hold = null;
      swallow = false;
      var result = check(key, name);
      if (result !== 'ok') return result;
      var v = view();
      if (textOf(v.composer)) return 'draft';
      if (reply && !replyState(v)) return 'replyGone';
      if (!reply && staged(v)) return 'staged';
      var found = quickButton(v);
      lastHold = found ? 'pressed' : 'no button';
      if (!found) return 'holdMissing';
      var r = found.el.getBoundingClientRect(), x = Math.round(r.left + r.width / 2), y = Math.round(r.top + r.height / 2);
      var top = document.elementFromPoint(x, y);
      if (!top || !(found.el.contains(top) || top.contains(found.el))) return 'holdMissing';
      hold = { key: key, name: name, reply: !!reply, el: found.el, emoji: found.emoji, last: lastOwn(v) };
      hold.start = holdHeights(v);
      return x + ',' + y;
    },
    // Checked again right before letting go.
    holdCheck: function () {
      if (!hold || !hold.el.isConnected) return 'failed';
      var result = check(hold.key, hold.name);
      if (result !== 'ok') return result;
      return textOf(view().composer) ? 'draft' : 'ok';
    },
    // How much Facebook's emoji has grown, in percent.
    holdSize: function () {
      if (!hold || !hold.el.isConnected) return '0';
      var now = holdHeights(view()), grown = now.button / Math.max(1, hold.start.button);
      if (hold.start.picture) grown = Math.max(grown, now.picture / hold.start.picture);
      hold.max = Math.max(hold.max || 0, grown);
      return String(Math.round(grown * 100));
    },
    // Only proof counts: it must have grown while held, and be back to its normal size now.
    holdReset: function () {
      if (!hold || !hold.el.isConnected || !(hold.max >= 1.08)) return 'wait';
      var now = holdHeights(view());
      return now.button <= hold.start.button * 1.04 && (!hold.start.picture || now.picture <= hold.start.picture * 1.04) ? 'ok' : 'wait';
    },
    holdSwallow: function (value) { swallow = !!value; return 'ok'; },
    holdResult: function () {
      var last = lastOwn(view());
      return hold && last && last !== hold.last ? 'ok' : 'wait';
    },
    holdDone: function (how) {
      lastHold = how + (hold && hold.max ? ', grew to ' + Math.round(hold.max * 100) + '%' : '');
      hold = null;
      swallow = false;
      schedule();
      return 'ok';
    },
    recording: function () { return panel && panel.kind === 'voice' && recording(view()) ? 'ok' : 'none'; },
    mic: function () { return micOn() ? 'on' : 'off'; },
    stopMic: function () {
      streams.forEach(function (stream) { stream.getTracks().forEach(function (track) { track.stop(); }); });
      return micOn() ? 'on' : 'off';
    },
    cancelReply: function () {
      var v = view(), base = baseOf(), now = measure(v);
      if (!replyState(v)) return 'ok';
      if (!now || !base) return 'missing';
      var fresh = innermost(now.list.filter(function (button) { return base.list.indexOf(button) < 0; }));
      var named = fresh.filter(function (button) { return /cancel|close|remove|dismiss|取消|關閉|移除|关闭/i.test(labelOf(button)); });
      var button = named.length === 1 ? named[0] : fresh.length === 1 ? fresh[0] : null;
      if (!button) return 'missing';
      button.click();
      schedule();
      return 'ok';
    },
    download: function (id) {
      var part = partsById.get(String(id));
      if (!part || !part.isConnected || part.tagName !== 'A') return 'missing';
      part.click();
      return 'ok';
    },
    // Full-size copy of an encrypted picture, only when the viewer opens it.
    full: function (id) {
      var img = partsById.get(String(id));
      if (!img || !img.isConnected || img.tagName !== 'IMG' || !/^(blob|data):/.test(sourceOf(img)) || !img.naturalWidth) return 'missing';
      var scale = Math.min(1, 4096 / Math.max(img.naturalWidth, img.naturalHeight)), canvas = document.createElement('canvas');
      canvas.width = Math.round(img.naturalWidth * scale);
      canvas.height = Math.round(img.naturalHeight * scale);
      canvas.getContext('2d').drawImage(img, 0, 0, canvas.width, canvas.height);
      bridge.postMessage({ type: 'media', ref: 'full:' + id, data: canvas.toDataURL('image/webp', 0.92) });
      return 'ok';
    },
    owns: function (key, name) {
      var result = check(key, name);
      return result !== 'ok' ? result : focused(view().composer) ? 'ok' : 'focus';
    },
    cleared: function (key) {
      if (activeKey() !== key) return 'thread';
      var composer = view().composer;
      return composer && !textOf(composer) ? 'ok' : 'content';
    },
    pause: function (value) { paused = !!value; lastSent = ''; schedule(); return 'ok'; },
    resync: function () {
      lastSent = '';
      media.forEach(function (item) { item.sent = false; });
      scanSoon();
      return 'ok';
    },
    // Structure only: tags, roles, sizes and text lengths. No names, messages, ids or links.
    diagnose: function () {
      var v = view(), links = threadLinks(), out = [];
      function outline(el, depth) {
        if (depth > 11 || out.length > 420) return;
        var r = el.getBoundingClientRect(), attrs = [];
        ['role', 'dir', 'type', 'multiple', 'contenteditable', 'aria-current', 'aria-modal', 'aria-haspopup'].forEach(function (name) {
          if (el.hasAttribute(name)) attrs.push(name + '=' + String(el.getAttribute(name)).replace(/[^a-z-]/gi, '').slice(0, 16));
        });
        ['aria-label', 'aria-roledescription', 'alt', 'href', 'download'].forEach(function (name) {
          if (el.hasAttribute(name)) attrs.push(name + '(' + el.getAttribute(name).length + ')');
        });
        var own = 0;
        for (var node = el.firstChild; node; node = node.nextSibling) if (node.nodeType === 3) own += node.data.trim().length;
        out.push(new Array(depth + 1).join(' ') + el.tagName.toLowerCase() + (attrs.length ? '[' + attrs.join(' ') + ']' : '') +
          ' ' + Math.round(r.left) + ',' + Math.round(r.top) + ' ' + Math.round(r.width) + 'x' + Math.round(r.height) +
          (own ? ' text(' + own + ') font ' + fontSize(el) + '/' + getComputedStyle(el).fontWeight : ''));
        if (!/^svg$/i.test(el.tagName)) for (var child = el.firstElementChild; child; child = child.nextElementSibling) outline(child, depth + 1);
      }
      var rows = v.log ? messageRows(v.log) : [], kinds = {};
      (v.log ? readMessages(v) : []).forEach(function (m) { var k = m.kind + '/' + m.side; kinds[k] = (kinds[k] || 0) + 1; });
      out.push('path ' + location.pathname.replace(/\/t\/[^/]+/, '/t/#').replace(/[^a-z0-9\/#_]/gi, '').slice(0, 60));
      out.push('page ' + pageKind(links.length > 0) + ', viewport ' + innerWidth + 'x' + innerHeight + ', dialog ' + !!blockingDialog(v) + ', popups ' + floating().length);
      out.push('list ' + links.length + ' (encrypted ' + links.filter(function (l) { return /^e2ee/.test(l.key); }).length + '), in navigation ' +
        links.filter(function (l) { return l.link.closest('[role="navigation"]'); }).length);
      out.push('main ' + all('[role="main"]').length + ', editors ' + all('[role="textbox"][contenteditable="true"]').length +
        ', log ' + (v.log ? v.log.getAttribute('role') || 'scroll area' : 'none') + ', rows ' + rows.length + ', parsed ' + JSON.stringify(kinds));
      out.push('recipient check ' + check(activeKey(), listedName(activeKey())) + ', header texts ' + headerNames(v).length);
      var footer = footerOf(v), size = measure(v);
      out.push('file fields: writing area ' + (footer ? all('input[type="file"]', footer).length : 0) + ', chat ' + (v.main ? all('input[type="file"]', v.main).length : 0) +
        ', page ' + all('input[type="file"]').length + '; writing area ' + (size ? Math.round(size.height) + 'px, buttons ' + size.buttons + ', media ' + size.media + ', texts ' + size.texts.length : 'none') + ', waiting ' + staged(v));
      out.push('tools: ' + Object.keys(TOOLS).map(function (name) { var tool = v.composer && toolButton(v, name); return name + ' ' + (tool ? tool.how : 'none'); }).join(', ') +
        '; quick emoji ' + (v.composer ? (quickEmoji(v).emoji ? 'emoji' : 'no emoji') + (quickEmoji(v).grow ? ', button found' : ', no button') : 'none') + ', last hold ' + lastHold + '; last: ' + lastTool + '; microphone ' + micOn());
      out.push('message menu: last ' + lastAction + '; presence ' + (function (found) { return found ? (found.now ? 'now' : found.unit ? 'ago' : 'other') : 'none'; })(presenceOf(v, listedName(activeKey()))) +
        '; header texts ' + headerNames(v).map(function (text) { return text.length; }).join('/'));
      var active = threadLinks().filter(function (item) { return item.key === activeKey(); }).map(readThread)[0], receipts = v.log ? readReceipts(v.log, active) : [];
      out.push('read receipts: by words ' + receipts.filter(function (item) { return item.how === 'words'; }).length + ', by picture ' + receipts.filter(function (item) { return item.how === 'picture'; }).length +
        ', other tiny pictures ' + (v.log ? all('img,image', v.log) : []).filter(function (el) {
          var width = el.getBoundingClientRect().width;
          return width >= 8 && width <= 24 && !isEmoji(el) && !receipts.some(function (item) { return item.el === el; });
        }).length);
      out.push('labels: rows with a label ' + rows.filter(function (row) { return readLabels(row).length; }).length + ' of ' + rows.length +
        ', hidden ' + rows.filter(function (row) { return readLabels(row).some(function (label) { return label.hidden; }); }).length);
      var parts = [];
      rows.slice().reverse().forEach(function (row) {
        all('[role="img"],[style*="background"],canvas,img,image', row).forEach(function (el) {
          var r = el.getBoundingClientRect();
          if (r.width < 40 || r.height < 28 || parts.length >= 12) return;
          var style = getComputedStyle(el), back = backgroundOf(style), src = back || (/^(img|image)$/i.test(el.tagName) ? sourceOf(el) : '');
          var sheet = back ? sheetOf(el, style, back) : null, motion = motions.get(el);
          parts.push(el.tagName.toLowerCase() + (el.getAttribute('role') ? '[' + el.getAttribute('role').replace(/[^a-z]/gi, '').slice(0, 16) + ']' : '') + ' ' + Math.round(r.width) + 'x' + Math.round(r.height) +
            ' from ' + (!src ? 'none' : remote(src) ? 'facebook' : /^blob:/.test(src) ? 'blob' : /^data:/.test(src) ? 'data' : 'elsewhere') +
            (back ? ' size ' + style.backgroundSize.replace(/[^0-9a-z.% ]/gi, '').slice(0, 24) + ' sheet ' + (sheet ? sheet.cols + 'x' + sheet.rows : 'no') + (motion ? ' frames ' + motion.frames + '/' + motion.interval : '') : '') +
            (el.tagName === 'IMG' ? ' loaded ' + (el.complete && el.naturalWidth > 0) : '') + (el.tagName === 'CANVAS' ? ' canvas ' + el.width + 'x' + el.height : ''));
        });
      });
      out.push('pictures in messages: ' + (parts.join('; ') || 'none') + '; sticker labels ' + rows.filter(function (row) { return readLabels(row).some(function (label) { return STICKER.test(label.text); }); }).length);
      out.push('areas: header ' + !!headerBox(v) + ', list ' + !!listBox(v));
      if (footer) { out.push('--- writing area'); outline(footer, 0); }
      links.slice(0, 2).forEach(function (item, i) { out.push('--- list item ' + (i + 1)); outline(item.link, 0); });
      rows.slice(-4).forEach(function (row, i) { out.push('--- message row ' + (i + 1)); outline(row, 0); });
      return out.join('\n');
    }
  };
  Object.defineProperty(window, '__messengerWindow', {
    value: function (name, args) {
      try { return Object.prototype.hasOwnProperty.call(actions, name) ? actions[name].apply(null, args || []) : 'missing'; }
      catch (e) { return 'error'; }
    }
  });

  new MutationObserver(schedule).observe(document, {
    childList: true, subtree: true, characterData: true, attributes: true, attributeFilter: ['aria-current', 'aria-label', 'alt', 'title', 'src', 'href']
  });
  document.addEventListener('load', schedule, true);
  addEventListener('resize', schedule);
  addEventListener('popstate', schedule);
  schedule();
})();
