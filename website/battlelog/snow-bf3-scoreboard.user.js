// ==UserScript==
// @name         Snow: BF3 live scoreboard on Battlelog
// @namespace    https://snow-launcher.github.io/
// @version      1.0.0
// @description  Shows Battlefield 3's live scoreboard on Battlelog server pages again, with data from the Snow launcher running on this PC.
// @homepageURL  https://snow-launcher.github.io/
// @downloadURL  https://snow-launcher.github.io/battlelog/snow-bf3-scoreboard.user.js
// @match        https://battlelog.battlefield.com/*
// @run-at       document-start
// @grant        none
// ==/UserScript==

(function () {
    "use strict";

    var SNOW = "http://127.0.0.1:3215";
    var BF3 = 2;
    var PC = 1;

    function patchBase(base) {
        if (!base || base.snowScoreboard || typeof base.liveScoreboardEnabled !== "function") return;
        var enabled = base.liveScoreboardEnabled;
        base.liveScoreboardEnabled = function (game, platform) {
            if (+game === BF3 && +platform === PC) return true;
            return enabled.apply(this, arguments);
        };
        base.snowScoreboard = true;
    }

    function patchLauncher(launcher) {
        if (!launcher || launcher.snowScoreboard || typeof launcher.queryServer !== "function") return;
        var query = launcher.queryServer;
        launcher.queryServer = function (server, callback) {
            if (!server || +server.game !== BF3 || !server.guid || !server.gameId) return query.apply(this, arguments);
            var url = SNOW + "/snow/scoreboard?guid=" + encodeURIComponent(server.guid) + "&gameId=" + encodeURIComponent(String(server.gameId));
            fetch(url)
                .then(function (response) { return response.json(); })
                .then(function (answer) { callback(launcher.createLiveScoreboardData(answer)); })
                .catch(function () { callback({ status: "UNKNOWN_ERROR", result: {} }); });
        };
        launcher.snowScoreboard = true;
    }

    function whenSet(name, patch) {
        if (window[name]) {
            patch(window[name]);
            return;
        }
        var value;
        Object.defineProperty(window, name, {
            configurable: true,
            enumerable: true,
            get: function () { return value; },
            set: function (next) {
                value = next;
                patch(next);
            }
        });
    }

    whenSet("base", patchBase);
    whenSet("launcher", patchLauncher);
})();
