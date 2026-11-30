// Safe area (notch / camera cutout / home indicator) for the WebGL build.
// The page uses viewport-fit=cover, so the canvas reaches under the notch;
// the browser reports the covered margins only via CSS env(safe-area-inset-*).
// A hidden probe element turns them into pixel values.
// Returns the inset of the given side as a fraction of the canvas size
// (0 = top, 1 = bottom, 2 = left, 3 = right) - independent of devicePixelRatio.
mergeInto(LibraryManager.library, {
  MO_GetSafeAreaInset: function (side) {
    var probe = document.getElementById("mo-safe-area-probe");
    if (!probe) {
      probe = document.createElement("div");
      probe.id = "mo-safe-area-probe";
      probe.style.cssText =
        "position:fixed;left:0;top:0;width:0;height:0;visibility:hidden;pointer-events:none;" +
        "padding-top:env(safe-area-inset-top,0px);padding-bottom:env(safe-area-inset-bottom,0px);" +
        "padding-left:env(safe-area-inset-left,0px);padding-right:env(safe-area-inset-right,0px);";
      document.body.appendChild(probe);
    }
    var cs = window.getComputedStyle(probe);
    var value = side === 0 ? cs.paddingTop : side === 1 ? cs.paddingBottom : side === 2 ? cs.paddingLeft : cs.paddingRight;
    var canvas = Module["canvas"];
    var size = side < 2
      ? (canvas && canvas.clientHeight) || window.innerHeight
      : (canvas && canvas.clientWidth) || window.innerWidth;
    var px = parseFloat(value) || 0;
    return size > 0 ? px / size : 0;
  }
});
