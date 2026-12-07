// The body of the portal theme script (see PortalThemeScript.cs, which wraps it and supplies css and id).
// PortalTheme.css sets the overlay's look; this pass catches colours the stylesheet can't reach, because the
// site's scripts set them on the elements themselves: white or grey panels go dark, blue and purple go teal,
// dark text goes light, light borders go faint. It follows the page as it changes (the portal is a React app).
// window.__orgbotTheme.off() puts every colour back.
var T = window.__orgbotTheme;
if (!T) {
  T = window.__orgbotTheme = (function () {
    var TEXT = '#eceef2', DIM = '#8e95a3', ACCENT = '#5ccad6', SURFACE = '#151a20', SCREEN = '#0e1318',
        GLASS = 'rgba(255, 255, 255, 0.08)', TEAL_SOFT = 'rgba(79, 195, 209, 0.14)', LINE = 'rgba(255, 255, 255, 0.1)',
        FILL = 'linear-gradient(135deg, #4fc3d1 0%, #3a9fb5 100%)',
        TINT = 'linear-gradient(135deg, rgba(79, 195, 209, 0.16) 0%, rgba(58, 159, 181, 0.06) 100%)',
        TINT_LINE = '1px solid rgba(79, 195, 209, 0.22)';
    var SKIP = /^(IMG|VIDEO|CANVAS|IFRAME|SVG|PATH|G|USE|PICTURE|SOURCE|SCRIPT|STYLE|LINK|META|NOSCRIPT|BR|HEAD|TITLE|OPTION)$/i;
    var BUTTON = 'button, [role="button"], input[type="submit"], input[type="button"], .wp-element-button, ' +
                 '.wp-block-button__link, .shared-button, a[class*="button"], a[class*="btn"]';
    var active = false, observer = null, touched = new Set(), pending = new Set(), queued = false;
    var original = new WeakMap(); // the site's own background of each element, before ours
    var sitePrimary = { r: 59, g: 130, b: 246, a: 1 }; // the site's main button colour (read from the page when it has one)

    function colour(text) {
      text = (text || '').trim();
      var m = /^#([0-9a-f]{3}|[0-9a-f]{6})$/i.exec(text);
      if (m) {
        var h = m[1].length === 3 ? m[1].replace(/./g, '$&$&') : m[1];
        return { r: parseInt(h.substr(0, 2), 16), g: parseInt(h.substr(2, 2), 16), b: parseInt(h.substr(4, 2), 16), a: 1 };
      }
      return rgb(text);
    }
    function distance(a, b) { return Math.abs(a.r - b.r) + Math.abs(a.g - b.g) + Math.abs(a.b - b.b); }

    function rgb(text) {
      var m = /rgba?\(([^)]+)\)/.exec(text || '');
      if (!m) return null;
      var p = m[1].split(/[\s,\/]+/).filter(Boolean).map(parseFloat);
      return { r: p[0], g: p[1], b: p[2], a: p.length > 3 ? p[3] : 1 };
    }
    function lum(c) { return (0.2126 * c.r + 0.7152 * c.g + 0.0722 * c.b) / 255; }
    function hsl(c) {
      var r = c.r / 255, g = c.g / 255, b = c.b / 255, max = Math.max(r, g, b), min = Math.min(r, g, b);
      var l = (max + min) / 2, d = max - min, h = 0, s = 0;
      if (d > 0.0001) {
        s = d / (1 - Math.abs(2 * l - 1));
        h = max === r ? ((g - b) / d) % 6 : max === g ? (b - r) / d + 2 : (r - g) / d + 4;
        h = (h * 60 + 360) % 360;
      }
      return { h: h, s: s, l: l };
    }
    // The site's blues and purples (and Discord's blurple) become the overlay's teal.
    function blueish(c) { var x = hsl(c); return x.s > 0.35 && x.h >= 180 && x.h <= 290 && lum(c) > 0.04; }
    function colours(text) {
      var out = [], re = /rgba?\([^)]+\)/g, m;
      while ((m = re.exec(text))) out.push(rgb(m[0]));
      return out;
    }

    function set(el, prop, value) {
      if (!el.__ob) { el.__ob = {}; touched.add(el); }
      if (!(prop in el.__ob)) el.__ob[prop] = [el.style.getPropertyValue(prop), el.style.getPropertyPriority(prop)];
      el.style.setProperty(prop, value, 'important');
      el.__ob[prop][2] = el.style.getPropertyValue(prop);   // what ours reads back as (see restore)
    }
    function restore(el) {
      var saved = el.__ob;
      if (!saved) return;
      for (var prop in saved) {
        // If the site has set this since (a row coloured after it was drawn), its new value stays.
        if (el.style.getPropertyValue(prop) !== saved[prop][2]) continue;
        if (saved[prop][0]) el.style.setProperty(prop, saved[prop][0], saved[prop][1]);
        else el.style.removeProperty(prop);
      }
      el.__ob = null;
      touched.delete(el);
    }

    // A "button" that is really a row or a card: tall, wide, or holding several blocks of text.
    function isPanel(el) {
      var r = el.getBoundingClientRect();
      return r.height >= 48 || r.width >= 320 || el.querySelectorAll('div, p, small, h1, h2, h3, h4, h5, h6').length >= 2;
    }

    // The overlay's own teal fill (from PortalTheme.css) on a button.
    function tealFilled(image) {
      return image.indexOf('gradient') >= 0 && colours(image).some(function (c) {
        var x = hsl(c); return x.h >= 175 && x.h <= 200 && x.s > 0.3;
      });
    }

    // The site's own background of an element (ours are taken off before it is read).
    function siteBackground(el) { return original.get(el) || null; }
    function siteBlue(el) { return siteKind(siteBackground(el)) === 'blue'; }

    // What colour the site itself gives a button: blue (its main colour), grey, red, green, amber, or none.
    function siteKind(b) {
      if (!b) return 'none';
      if (b.img.indexOf('gradient') >= 0) {
        var stops = colours(b.img);
        if (stops.some(blueish)) return 'blue';
        if (stops.length) return siteKind({ bg: 'rgba(' + stops[0].r + ',' + stops[0].g + ',' + stops[0].b + ',1)', img: 'none' });
      }
      var c = rgb(b.bg);
      if (!c || c.a < 0.1) return 'none';
      var x = hsl(c);
      if (x.s < 0.2 || x.l < 0.08) return 'grey';
      if (x.h < 20 || x.h >= 335) return 'red';
      if (x.h >= 80 && x.h < 170) return 'green';
      if (x.h >= 20 && x.h < 65) return 'amber';
      return 'blue'; // blues, teals and purples are the site's main colour
    }

    // Buttons keep what their colour means, in the overlay's palette: the site's main colour becomes solid teal,
    // grey ones go quiet glass, and red, green and amber ones become soft versions of themselves.
    var BUTTON_LOOK = {
      blue: [FILL, '#ffffff'],
      grey: ['rgba(255, 255, 255, 0.08)', TEXT],
      red: ['rgba(255, 107, 129, 0.16)', '#ff6b81'],
      green: ['rgba(74, 222, 128, 0.14)', '#4ade80'],
      amber: ['rgba(255, 181, 71, 0.16)', '#ffb547']
    };
    // Buttons inside a table (column headings, a price or buy button on every row) repeat down the whole page, so
    // solid colour there turns into a wall of it: they get the soft version instead.
    var SOFT_LOOK = {
      blue: ['rgba(79, 195, 209, 0.12)', ACCENT, '1px solid rgba(79, 195, 209, 0.3)'],
      grey: ['rgba(255, 255, 255, 0.06)', TEXT, '1px solid ' + LINE],
      red: ['rgba(255, 107, 129, 0.12)', '#ff6b81', '1px solid rgba(255, 107, 129, 0.3)'],
      green: ['rgba(74, 222, 128, 0.12)', '#4ade80', '1px solid rgba(74, 222, 128, 0.3)'],
      amber: ['rgba(255, 181, 71, 0.12)', '#ffb547', '1px solid rgba(255, 181, 71, 0.3)']
    };
    var IN_TABLE = 'td *, th *, td, th, [role="cell"] *, [role="gridcell"] *, [role="columnheader"] *, [role="row"] *';
    var IN_HEADING = 'th *, th, thead *, [role="columnheader"] *, [role="columnheader"]';

    // Tabs and site menus are styled by PortalTheme.css and left alone here.
    var NOT_ACTION = '[role="tab"], .shared-tab, nav *, header *, .wp-block-navigation *, [class*="toggle-switch"], [class*="icon-button"]';

    // A row of two or more blue buttons is a toggle group (Both / Have / Want, Active / Archived): only the one that
    // is picked stays solid teal, the rest go quiet, so you can see which is picked. 'on', 'off', or null if the
    // button isn't in such a group or the site gives no way to tell.
    var PICKED = '[aria-pressed="true"], [aria-selected="true"], [aria-checked="true"], [aria-current="true"], ' +
                 '[class*="active"], [class*="selected"], [class*="current"], [class*="checked"], [data-state="on"], [data-state="active"]';
    function toggleState(el) {
      var parent = el.parentElement;
      if (!parent) return null;
      var group = Array.from(parent.children).filter(function (c) { return c.matches(BUTTON); });
      if (group.length < 2) return null;
      var blue = group.filter(siteBlue);
      if (blue.length < 2) return null;
      var picked = group.filter(function (c) { return c.matches(PICKED) && !/inactive|unselected/i.test(c.className); });
      if (picked.length && picked.length < group.length) return picked.indexOf(el) >= 0 ? 'on' : 'off';
      // Nothing marked: the site may show the picked one in a different shade from the others.
      var keyOf = function (c) { var b = siteBackground(c); return b ? b.bg + '|' + b.img : ''; };
      var counts = {};
      group.forEach(function (c) { var k = keyOf(c); counts[k] = (counts[k] || 0) + 1; });
      var keys = Object.keys(counts);
      if (keys.length < 2) return null;
      var mine = keyOf(el);
      var unique = keys.filter(function (k) { return counts[k] === 1; });
      if (unique.length === 1 && keys.length === 2) return counts[mine] === 1 ? 'on' : 'off'; // one differs from the rest
      // Every shade differs: the one closest to the site's main button colour is the picked one.
      var near = function (c) { var b = siteBackground(c); var x = b && (rgb(b.bg) || colours(b.img)[0]); return x ? distance(x, sitePrimary) : 1e9; };
      var best = group.reduce(function (a, c) { return near(c) < near(a) ? c : a; });
      var tie = group.filter(function (c) { return near(c) === near(best); }).length > 1;
      return tie ? null : (el === best ? 'on' : 'off');
    }

    // The first thing at the top left of a box is a picture (a card that starts with an image stays edge to edge).
    function startsWithPicture(el) {
      var first = el.firstElementChild;
      for (var depth = 0; first && depth < 4; depth++) {
        if (/^(IMG|PICTURE|FIGURE|VIDEO|CANVAS)$/.test(first.tagName)) return true;
        if (getComputedStyle(first).backgroundImage.indexOf('url(') >= 0) return true;
        first = first.firstElementChild;
      }
      return false;
    }

    var ROW = /^(TR|TD|TH|TBODY)$/, ROW_ROLE = '[role="row"], [role="cell"], [role="gridcell"]';
    // A coloured row or area at a soft strength, so a table of them reads as separate rows, not one block of colour:
    // a faint wash of the colour, a solid strip of it down the left edge of the row, and a thin line under it.
    function soften(el, c, set) {
      var rgbText = c.r + ', ' + c.g + ', ' + c.b;
      var top = Math.max(c.r, c.g, c.b, 1), k = Math.max(1, 210 / top);          // the strip: the same colour, bright
      var strip = 'rgb(' + Math.round(c.r * k) + ', ' + Math.round(c.g * k) + ', ' + Math.round(c.b * k) + ')';
      if (el.tagName === 'TD' || el.tagName === 'TH' || el.matches('[role="cell"], [role="gridcell"]')) {
        set(el, 'background-color', 'rgba(' + rgbText + ', 0.13)');
        var first = !el.previousElementSibling;
        set(el, 'box-shadow', (first ? 'inset 3px 0 0 ' + strip + ', ' : '') + 'inset 0 -1px 0 rgba(255, 255, 255, 0.07)');
      } else if (el.tagName === 'TR') {
        set(el, 'background-color', 'rgba(' + rgbText + ', 0.13)');
        // A row's own shadow isn't drawn in every table, so the strip and line go on its cells.
        Array.from(el.children).forEach(function (cell, i) {
          set(cell, 'box-shadow', (i === 0 ? 'inset 3px 0 0 ' + strip + ', ' : '') + 'inset 0 -1px 0 rgba(255, 255, 255, 0.07)');
        });
      } else {
        set(el, 'background-color', 'rgba(' + rgbText + ', 0.13)');
        set(el, 'box-shadow', 'inset 3px 0 0 ' + strip + ', inset 0 -1px 0 rgba(255, 255, 255, 0.07)');
      }
    }

    // Does the box's text start right at its edge? Looks at the first few bits of text inside it.
    function textAtEdge(el, rect) {
      var walker = document.createTreeWalker(el, NodeFilter.SHOW_TEXT), node, n = 0, range = document.createRange();
      while ((node = walker.nextNode()) && n < 4) {
        if (!node.nodeValue.trim()) continue;
        n++;
        range.selectNodeContents(node);
        var r = range.getBoundingClientRect();
        if (r.width === 0) continue;
        if (r.left - rect.left < 10 || rect.right - r.right < 4) return true;
        return false;
      }
      return false;
    }
    // A box drawn as a card: a border, a shadow or its own background, with rounded corners.
    function looksLikeCard(cs) {
      var edged = ['Top', 'Right', 'Bottom', 'Left'].every(function (side) { return parseFloat(cs['border' + side + 'Width']) >= 1; });
      var shadow = cs.boxShadow && cs.boxShadow !== 'none';
      var b = rgb(cs.backgroundColor), filled = b && b.a > 0.03;
      return edged || ((shadow || filled) && parseFloat(cs.borderTopLeftRadius) >= 4);
    }

    function wanted(el) {
      return el.nodeType === 1 && !SKIP.test(el.tagName) && el.id !== id && !(el.closest && el.closest('svg'));
    }

    // Works out the colours one element needs. Reads only; scan() does the writing afterwards, all at once.
    function decide(el) {
      var out = [];
      function set(target, prop, value) { out.push([prop, value, target]); }
      var cs = getComputedStyle(el);
      var button = el.matches(BUTTON);
      var image = cs.backgroundImage || 'none', picture = image.indexOf('url(') >= 0;
      var bg = rgb(cs.backgroundColor), keepText = false;
      var rect = el.getBoundingClientRect();
      var panel = button && !picture && isPanel(el);
      var toggle = button && !panel ? toggleState(el) : null;
      var chip = button && !panel && !toggle && (el.textContent || '').trim().length > 0 &&
                 ((rect.height > 0 && rect.height < 30 && parseFloat(cs.fontSize) <= 12.5 &&
                   (tealFilled(image) || (bg && bg.a > 0.35 && blueish(bg)))) ||
                  (el.matches(IN_HEADING) && siteKind(siteBackground(el)) !== 'none'));
      var big = rect.width >= 220 && rect.height >= 34;
      var action = button && !panel && !toggle && !chip && !picture && !el.matches(NOT_ACTION);

      if (toggle) {
        set(el, 'background', toggle === 'on' ? FILL : GLASS);
        set(el, 'color', toggle === 'on' ? '#ffffff' : TEXT);
        set(el, 'border', toggle === 'on' ? '0' : '1px solid ' + LINE);
        set(el, 'box-shadow', 'none');
      } else if (chip) {
        // Small badge-like buttons ("PARTICIPATION HISTORY", sortable column headings): a teal pill, readable.
        set(el, 'background', 'rgba(79, 195, 209, 0.14)');
        set(el, 'border', TINT_LINE);
        set(el, 'color', ACCENT);
        set(el, 'box-shadow', 'none');
      } else if (action) {
        var kind = siteKind(siteBackground(el)), text = (el.textContent || '').trim().length > 0;
        if (kind === 'none' && text && el.matches(IN_TABLE)) {
          // A price or buy button drawn as bare text in a table row: the same soft outlined button as the rest.
          set(el, 'background', SOFT_LOOK.blue[0]);
          set(el, 'color', SOFT_LOOK.blue[1]);
          set(el, 'border', SOFT_LOOK.blue[2]);
        } else if (kind === 'none') {
          // A button the site draws without a background (a link-style or icon button) stays that way.
          set(el, 'background', 'transparent');
          set(el, 'color', text ? ACCENT : DIM);
          set(el, 'border', '0');
        } else if (el.matches(IN_TABLE)) {
          set(el, 'background', SOFT_LOOK[kind][0]);
          set(el, 'color', SOFT_LOOK[kind][1]);
          set(el, 'border', SOFT_LOOK[kind][2]);
        } else {
          set(el, 'background', BUTTON_LOOK[kind][0]);
          set(el, 'color', BUTTON_LOOK[kind][1]);
          set(el, 'border', '0');
        }
        set(el, 'box-shadow', 'none');
      } else if (panel) {
        // Big clickable rows and tiles (expandable rows, timeline cards) get the overlay's soft teal card, not
        // the solid teal of an action button, which is too loud over a large area.
        set(el, 'background', TINT);
        set(el, 'border', TINT_LINE);
        set(el, 'box-shadow', 'none');
        set(el, 'color', TEXT);
      } else if (!button && bg && bg.a > 0.05 && bg.a <= 0.35 && !picture && hsl(bg).s > 0.3 &&
                 (ROW.test(el.tagName) || el.matches(ROW_ROLE))) {
        soften(el, bg, set);                                              // rows tinted with see-through colour
      } else if (!button && bg && bg.a > 0.35 && !picture) {
        var L = lum(bg), H = hsl(bg);
        if (H.s > 0.3 && L > 0.03 && (ROW.test(el.tagName) || el.matches(ROW_ROLE))) {
          soften(el, bg, set);                                            // coloured table rows, blue ones too
        } else if (blueish(bg)) {
          if (button) set(el, 'background', FILL); else set(el, 'background-color', TEAL_SOFT);
        } else if (L > 0.6 && H.s < 0.35) {
          set(el, 'background-color', button ? GLASS : SURFACE);        // white and light grey panels
        } else if (L > 0.22 && H.s < 0.15) {
          set(el, 'background-color', GLASS);                            // mid greys
        } else if (bg.r < 9 && bg.g < 9 && bg.b < 9) {
          set(el, 'background-color', SCREEN);                           // flat black
        } else if (!button && H.s > 0.3 && L > 0.05 && (big || ROW.test(el.tagName) || el.matches(ROW_ROLE))) {
          // A strong colour over a big area (a green table row...): keep the colour's meaning, at a soft strength.
          soften(el, bg, set);
        } else if (H.s > 0.45 && L > 0.3) {
          keepText = true;                                                // coloured status badges keep their text
        }
      }
      if (!panel && !toggle && !chip && !action && !picture && image.indexOf('gradient') >= 0) {
        var stops = colours(image).filter(function (c) { return c.a > 0.05; });
        var strong = stops.filter(function (c) { var x = hsl(c); return x.s > 0.3 && lum(c) > 0.05; });
        if (!button && strong.length && (big || ROW.test(el.tagName) || el.matches(ROW_ROLE))) {
          // Rows coloured by a gradient (the CCU Bazaar's savings colours): the same soft treatment as above.
          set(el, 'background-image', 'none');
          soften(el, strong.reduce(function (a, c) { return lum(c) > lum(a) ? c : a; }), set);
        } else if (stops.some(blueish)) {
          if (button) set(el, 'background', FILL); else { set(el, 'background-image', 'none'); set(el, 'background-color', TEAL_SOFT); }
        } else if (stops.length && stops.every(function (c) { return lum(c) > 0.6 && c.a > 0.3; })) {
          set(el, 'background-image', 'none');
          set(el, 'background-color', button ? GLASS : SURFACE);
        }
      }

      var fg = rgb(cs.color);
      if (fg && fg.a > 0.3 && !keepText && !panel && !toggle && !chip && !action) {
        var FL = lum(fg);
        var link = el.tagName === 'A' || (el.closest && el.closest('a'));
        if (blueish(fg)) set(el, 'color', link ? ACCENT : '#c5d3d8'); // blue text that isn't a link is just text
        else if (FL < 0.25) set(el, 'color', TEXT);
        else if (FL < 0.42) set(el, 'color', DIM);
      }

      ['Top', 'Right', 'Bottom', 'Left'].forEach(function (side) {
        if (parseFloat(cs['border' + side + 'Width']) <= 0) return;
        var bc = rgb(cs['border' + side + 'Color']);
        if (!bc || bc.a <= 0.2) return;
        var prop = 'border-' + side.toLowerCase() + '-color';
        if (blueish(bc)) set(el, prop, 'rgba(79, 195, 209, 0.45)');
        else if (lum(bc) > 0.45 && hsl(bc).s < 0.3) set(el, prop, LINE);
      });

      // Boxes with a border all round but no inner space, so their text touches the edge: give them the overlay's
      // card spacing. Boxes that start with a picture stay edge to edge.
      if (!button && /^(DIV|SECTION|ARTICLE|FIELDSET|LI|ASIDE|HEADER|FORM)$/.test(el.tagName) && rect.width > 120 &&
          parseFloat(cs.paddingLeft) < 12 && looksLikeCard(cs) && (el.textContent || '').trim().length > 0 &&
          !startsWithPicture(el) && textAtEdge(el, rect)) {
        // Card spacing like the overlay's: the module headers ("CCU Bazaar") and any box whose text touches its edge.
        set(el, 'padding-left', '22px');
        set(el, 'padding-right', '22px');
        if (parseFloat(cs.paddingTop) < 8) set(el, 'padding-top', '16px');
        if (parseFloat(cs.paddingBottom) < 8) set(el, 'padding-bottom', '16px');
      } else if (!button && /^inline/.test(cs.display) && rect.height > 0 && rect.height < 34 &&
                 ['Top', 'Right', 'Bottom', 'Left'].every(function (side) { return parseFloat(cs['border' + side + 'Width']) >= 1; }) &&
                 parseFloat(cs.paddingLeft) < 3 && (el.textContent || '').trim().length > 0) {
        set(el, 'padding', '2px 8px');                                   // small outlined labels ("4.10.3-LIVE")
      }
      return out;
    }

    // Recolours everything under the given elements, as one batch: one look at the site's own colours, then one
    // pass of decisions, then one of writes, so the page is only worked out a few times however much changed.
    function scan(roots) {
      var seen = new Set(), list = [];
      roots.forEach(function (root) {
        [root].concat(Array.from(root.getElementsByTagName('*'))).forEach(function (el) {
          if (!seen.has(el) && wanted(el)) { seen.add(el); list.push(el); }
        });
      });
      if (!list.length) return;
      var earlier = observer ? observer.takeRecords() : [];   // the site's changes not yet seen: kept for later
      list.forEach(restore);                      // look at the site's own colours, not ours from last time
      // Read the site's own colours with our stylesheet off for a moment (nothing is drawn in between), so a
      // grey or red button isn't mistaken for one of ours.
      var sheet = document.getElementById(id);
      if (sheet && sheet.sheet) sheet.sheet.disabled = true;
      var primary = colour(getComputedStyle(document.documentElement).getPropertyValue('--primary-color')) ||
                    (document.body && colour(getComputedStyle(document.body).getPropertyValue('--primary-color')));
      if (primary) sitePrimary = primary;
      list.forEach(function (el) {
        var c = getComputedStyle(el);
        original.set(el, { bg: c.backgroundColor, img: c.backgroundImage || 'none' });
      });
      if (sheet && sheet.sheet) sheet.sheet.disabled = false;
      var plans = list.map(decide);               // then read everything...
      list.forEach(function (el, i) {             // ...then write everything
        plans[i].forEach(function (p) { set(p[2] || el, p[0], p[1]); });
      });
      // What each of ours reads back as once all are written (setting one property can change how another reads).
      plans.forEach(function (plan, i) {
        plan.forEach(function (p) { var t = p[2] || list[i]; if (t.__ob && t.__ob[p[0]]) t.__ob[p[0]][2] = t.style.getPropertyValue(p[0]); });
      });
      if (observer) observer.takeRecords();                    // our own style changes: nothing to react to
      if (earlier.length) changed(earlier);
    }
    function queue(node) {
      pending.add(node);
      if (!queued) { queued = true; requestAnimationFrame(flush); }
    }
    function flush() {
      queued = false;
      var list = Array.from(pending).filter(function (n) { return n.isConnected && n.nodeType === 1; });
      pending.clear();
      if (!active || !list.length) return;
      // Drop anything inside another changed element: it's scanned with that one.
      var all = new Set(list);
      var roots = list.filter(function (n) {
        for (var up = n.parentElement; up; up = up.parentElement) if (all.has(up)) return false;
        return true;
      });
      scan(roots);
    }

    // Our stylesheet goes last in <head>, so it wins over the site's own.
    function put() {
      if (!active) return;
      var s = document.getElementById(id);
      if (!s) { s = document.createElement('style'); s.id = id; s.textContent = css; }
      var parent = document.head || document.documentElement;
      if (parent && parent.lastElementChild !== s) parent.appendChild(s);
    }
    function everything() { put(); watch(); if (document.body) queue(document.body); }

    function watch() {
      if (observer || !document.documentElement) return;
      observer = new MutationObserver(changed);
      observer.observe(document.documentElement, { childList: true, subtree: true, attributes: true, attributeFilter: ['class', 'style'] });
    }
    function changed(changes) {
        changes.forEach(function (c) {
          if (c.type === 'childList') {
            c.addedNodes.forEach(function (n) {
              if (n.nodeType !== 1 || n.id === id) return;
              if (n.tagName === 'STYLE' || n.tagName === 'LINK') {
                put();
                if (n.tagName === 'LINK') n.addEventListener('load', everything);
                if (document.body) queue(document.body);
              } else {
                queue(n);
              }
            });
          } else if (c.target.nodeType === 1) {
            // A class or style changed: a tab was picked, a row selected, a row coloured after it was drawn...
            // A row's change rescans the row, so its cells get their strip again.
            var t = c.target;
            queue(t.closest && t.closest('tr, [role="row"]') || t);
          }
        });
    }

    return {
      on: function () {
        active = true;
        put();
        watch();
        if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', everything);
        else everything();
        window.addEventListener('load', everything);
      },
      off: function () {
        active = false;
        if (observer) { observer.disconnect(); observer = null; }
        Array.from(touched).forEach(restore);
        var s = document.getElementById(id);
        if (s) s.remove();
      }
    };
  })();
}
T.on();
