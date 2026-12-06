(function () {
  var key = 'snow-theme';
  var root = document.documentElement;
  var dark = window.matchMedia('(prefers-color-scheme: dark)');

  function stored() {
    try { return localStorage.getItem(key); } catch (e) { return null; }
  }

  function current() {
    return root.getAttribute('data-theme') || (dark.matches ? 'dark' : 'light');
  }

  function apply(theme) {
    if (theme === 'light' || theme === 'dark') root.setAttribute('data-theme', theme);
    else root.removeAttribute('data-theme');
    var meta = document.querySelector('meta[name="theme-color"]');
    if (meta) meta.setAttribute('content', current() === 'dark' ? '#0E1014' : '#FFFFFF');
    var button = document.getElementById('theme-toggle');
    if (button) {
      var next = current() === 'dark' ? 'light' : 'dark';
      button.setAttribute('aria-label', 'Switch to ' + next + ' mode');
      button.setAttribute('title', 'Switch to ' + next + ' mode');
      button.setAttribute('data-shows', current());
    }
  }

  apply(stored());

  document.addEventListener('DOMContentLoaded', function () {
    apply(stored());
    var button = document.getElementById('theme-toggle');
    if (!button) return;
    button.addEventListener('click', function () {
      var next = current() === 'dark' ? 'light' : 'dark';
      try { localStorage.setItem(key, next); } catch (e) { }
      apply(next);
    });
  });

  dark.addEventListener('change', function () { if (!stored()) apply(null); });
})();
