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
    function blueish(c) { var x = hsl(c); return x.s > 0.35 && x.h >= 195 && x.h <= 290 && lum(c) > 0.04; }
    function colours(text) {
      var out = [], re = /rgba?\([^)]+\)/g, m;
      while ((m = re.exec(text))) out.push(rgb(m[0]));
      return out;
    }

    function set(el, prop, value) {
      if (!el.__ob) { el.__ob = {}; touched.add(el); }
      if (!(prop in el.__ob)) el.__ob[prop] = [el.style.getPropertyValue(prop), el.style.getPropertyPriority(prop)];
      el.style.setProperty(prop, value, 'important');
    }
    function restore(el) {
      var saved = el.__ob;
      if (!saved) return;
      for (var prop in saved) {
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

    function wanted(el) {
      return el.nodeType === 1 && !SKIP.test(el.tagName) && el.id !== id && !(el.closest && el.closest('svg'));
    }

    // Works out the colours one element needs. Reads only; scan() does the writing afterwards, all at once.
    function decide(el) {
      var out = [];
      function set(_, prop, value) { out.push([prop, value]); }
      var cs = getComputedStyle(el);
      var button = el.matches(BUTTON);
      var image = cs.backgroundImage || 'none', picture = image.indexOf('url(') >= 0;
      var bg = rgb(cs.backgroundColor), keepText = false;
      var panel = button && !picture && isPanel(el);

      if (panel) {
        // Big clickable rows and tiles (expandable rows, timeline cards) get the overlay's soft teal card, not
        // the solid teal of an action button, which is too loud over a large area.
        set(el, 'background', TINT);
        set(el, 'border', TINT_LINE);
        set(el, 'box-shadow', 'none');
        set(el, 'color', TEXT);
      } else if (bg && bg.a > 0.35 && !picture) {
        var L = lum(bg), H = hsl(bg);
        if (blueish(bg)) {
          if (button) set(el, 'background', FILL); else set(el, 'background-color', TEAL_SOFT);
        } else if (L > 0.6 && H.s < 0.35) {
          set(el, 'background-color', button ? GLASS : SURFACE);        // white and light grey panels
        } else if (L > 0.22 && H.s < 0.15) {
          set(el, 'background-color', GLASS);                            // mid greys
        } else if (bg.r < 9 && bg.g < 9 && bg.b < 9) {
          set(el, 'background-color', SCREEN);                           // flat black
        } else if (H.s > 0.45 && L > 0.3) {
          keepText = true;                                                // coloured status badges keep their text
        }
      }
      if (!panel && !picture && image.indexOf('gradient') >= 0) {
        var stops = colours(image);
        if (stops.some(blueish)) {
          if (button) set(el, 'background', FILL); else { set(el, 'background-image', 'none'); set(el, 'background-color', TEAL_SOFT); }
        } else if (stops.length && stops.every(function (c) { return lum(c) > 0.6 && c.a > 0.3; })) {
          set(el, 'background-image', 'none');
          set(el, 'background-color', button ? GLASS : SURFACE);
        }
      }

      var fg = rgb(cs.color);
      if (fg && fg.a > 0.3 && !keepText && !panel) {
        var FL = lum(fg);
        var link = el.tagName === 'A' || (el.closest && el.closest('a'));
        if (blueish(fg)) set(el, 'color', link || hsl(fg).l < 0.62 ? ACCENT : TEXT); // pale blue body text is just text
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
      return out;
    }

    function scan(root) {
      if (!root || root.nodeType !== 1) return;
      var list = [root].concat(Array.from(root.getElementsByTagName('*'))).filter(wanted);
      list.forEach(restore);                      // look at the site's own colours, not ours from last time
      var plans = list.map(decide);               // then read everything...
      list.forEach(function (el, i) {             // ...then write everything
        plans[i].forEach(function (p) { set(el, p[0], p[1]); });
      });
    }
    function queue(node) {
      pending.add(node);
      if (!queued) { queued = true; requestAnimationFrame(flush); }
    }
    function flush() {
      queued = false;
      var list = Array.from(pending);
      pending.clear();
      if (!active) return;
      list.forEach(function (n) { if (n.isConnected) scan(n); });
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
      observer = new MutationObserver(function (changes) {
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
            queue(c.target); // a class changed: a tab was picked, a row selected...
          }
        });
      });
      observer.observe(document.documentElement, { childList: true, subtree: true, attributes: true, attributeFilter: ['class'] });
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
