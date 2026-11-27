using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SensFinder.Core;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace SensFinder
{
    /// <summary>
    /// The whole app: setup, drills, round summaries and results, drawn with IMGUI so the
    /// project needs no prefabs or scenes. Flow: bias rounds (Phase A) then blind comparison
    /// blocks (Phase B) until the tuner converges.
    /// </summary>
    public sealed class App : MonoBehaviour
    {
        enum View { Setup, Calibrate, Interstitial, Running, RoundSummary, Results }

        const double MaxSessionMinutes = 45;
        const float RefHeight = 1080f;

        // scene
        Camera cam;
        PlayerLook look;
        Arena arena;
        HitSound sound;

        // settings
        UserSettings settings;
        GameProfile game;
        string dpiText;
        string sensText;
        List<SessionRecord> history;
        string setupError;

        // session
        View view = View.Setup;
        SensTuner tuner;
        SessionLength length;
        double sessionStart;
        readonly System.Random seeds = new System.Random();
        readonly List<RoundReport> allReports = new List<RoundReport>();
        RoundReport firstBiasReport;
        BiasDecision firstBias;
        BiasDecision lastBias;
        BracketDecision lastBracket;
        double finalCm360;
        string exportPath;
        string copiedNote;

        // current round / block
        List<System.Func<DrillBase>> queue;
        int queueIndex;
        DrillBase drill;
        DrillBase preview; // the next drill, built ahead so the interstitial can describe it
        List<TrialData> roundTrials = new List<TrialData>();
        double roundCm360;
        string roundLabel;
        bool inBracket;
        List<BracketCandidate> candidates;
        List<int> blockOrder;
        int blockIdx;
        List<RoundReport> blockReports;
        string interstitialNote;

        // GUI
        GUIStyle titleStyle, headStyle, textStyle, smallStyle, bigStyle, buttonStyle, fieldStyle;
        float guiScale = 1f;

        void Awake()
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;

            cam = Camera.main;
            if (cam == null)
            {
                var go = new GameObject("Main Camera");
                go.tag = "MainCamera";
                cam = go.AddComponent<Camera>();
                go.AddComponent<AudioListener>();
            }
            cam.transform.SetParent(null);
            cam.transform.position = Vector3.zero;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.12f, 0.13f, 0.15f);
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 500f;

            look = cam.GetComponent<PlayerLook>();
            if (look == null) look = cam.gameObject.AddComponent<PlayerLook>();

            arena = new Arena(cam.transform);
            sound = new HitSound(gameObject);

            settings = Storage.LoadSettings();
            history = Storage.LoadHistory();
            game = GameProfile.ById(settings.GameId);
            dpiText = settings.Dpi.ToString(CultureInfo.InvariantCulture);
            sensText = settings.GameSens.ToString(CultureInfo.InvariantCulture);
            ApplyFov();
            SetCursorLocked(false);
        }

        // ------------------------------------------------------------------ input / flow

        void Update()
        {
            bool clicked = false, esc = false, space = false, reset = false;
#if ENABLE_INPUT_SYSTEM
            var mouse = Mouse.current;
            var kb = Keyboard.current;
            clicked = mouse != null && mouse.leftButton.wasPressedThisFrame;
            esc = kb != null && kb.escapeKey.wasPressedThisFrame;
            space = kb != null && kb.spaceKey.wasPressedThisFrame;
            reset = kb != null && kb.rKey.wasPressedThisFrame;
#endif
            look.InputEnabled = view == View.Running || view == View.Calibrate;

            switch (view)
            {
                case View.Running:
                    if (esc)
                    {
                        AbortDrill();
                        break;
                    }
                    double now = Time.realtimeSinceStartupAsDouble;
                    drill.Step(now, look.Aim, clicked);
                    var tgt = drill.Target;
                    bool onTarget = drill.Kind == DrillKind.Tracking && tgt.Visible &&
                                    AngleMath.AngularDistance(look.Aim, tgt.Position) <= tgt.Radius;
                    arena.ShowTarget(tgt, onTarget);
                    if (drill.Finished) OnDrillFinished();
                    break;

                case View.Interstitial:
                    if (space) StartDrill();
                    break;

                case View.Calibrate:
                    if (reset) look.ResetCounters();
                    if (esc)
                    {
                        view = View.Setup;
                        SetCursorLocked(false);
                    }
                    break;
            }
        }

        void StartSession()
        {
            double dpi, sens;
            if (!ReadInputs(out dpi, out sens)) return;

            length = settings.Quick ? SessionLength.Quick : SessionLength.Standard;
            var ts = new TunerSettings { BlockCycles = settings.Quick ? 1 : 2 };
            tuner = new SensTuner(game.Cm360(sens, dpi), ts, seeds.Next());
            allReports.Clear();
            firstBiasReport = null;
            firstBias = null;
            lastBias = null;
            lastBracket = null;
            exportPath = null;
            copiedNote = null;
            sessionStart = Time.realtimeSinceStartupAsDouble;
            StartBiasRound();
        }

        bool ReadInputs(out double dpi, out double sens)
        {
            setupError = null;
            sens = 0;
            if (!TryParse(dpiText, out dpi) || dpi < 100 || dpi > 32000)
            {
                setupError = "Enter your mouse DPI (100 to 32000).";
                return false;
            }
            if (!TryParse(sensText, out sens) || sens <= 0 || sens > 100)
            {
                setupError = "Enter your current in-game sensitivity.";
                return false;
            }
            settings.Dpi = (float)dpi;
            settings.GameSens = (float)sens;
            settings.GameId = game.Id;
            Storage.SaveSettings(settings);
            return true;
        }

        void StartBiasRound()
        {
            inBracket = false;
            double cm = tuner.CurrentCm360;
            SetupQueue(cm, DrillPlans.BiasRound(cm, seeds.Next(), length, CurrentSpawnArea()), "A" + (tuner.BiasHistory.Count + 1));
        }

        void StartBracketRound()
        {
            inBracket = true;
            candidates = tuner.Candidates;
            blockOrder = tuner.BuildBlockOrder();
            blockIdx = 0;
            blockReports = new List<RoundReport>();
            StartBlock();
        }

        void StartBlock()
        {
            var c = candidates[blockOrder[blockIdx]];
            SetupQueue(c.Cm360, DrillPlans.Block(c.Cm360, seeds.Next(), length, CurrentSpawnArea()),
                "B" + (tuner.BracketHistory.Count + 1) + "." + (blockIdx + 1));
        }

        /// <summary>Play area sized to what the camera actually shows at the current window aspect.</summary>
        SpawnArea CurrentSpawnArea()
        {
            double v = cam.fieldOfView;
            double hfov = SensMath.HorizontalFovFromVertical(v, cam.aspect);
            return SpawnArea.ForView(hfov, v);
        }

        void SetupQueue(double cm360, List<System.Func<DrillBase>> drills, string label)
        {
            roundCm360 = cm360;
            queue = drills;
            queueIndex = 0;
            roundTrials = new List<TrialData>();
            roundLabel = label;
            look.DegPerCount = SensMath.DegPerCountFromCm360(cm360, settings.Dpi);
            interstitialNote = null;
            preview = queue[0]();
            view = View.Interstitial;
            SetCursorLocked(false);
        }

        void StartDrill()
        {
            drill = preview ?? queue[queueIndex]();
            preview = null;
            drill.ShotFired += hit =>
            {
                if (hit) sound.PlayHit();
            };
            look.ResetView();
            drill.Begin(Time.realtimeSinceStartupAsDouble);
            view = View.Running;
            SetCursorLocked(true);
        }

        void AbortDrill()
        {
            drill = null;
            preview = queue[queueIndex]();
            arena.HideTarget();
            interstitialNote = "Drill stopped. Its results were thrown away; it will start over.";
            view = View.Interstitial;
            SetCursorLocked(false);
        }

        void OnDrillFinished()
        {
            roundTrials.AddRange(drill.Completed);
            drill = null;
            arena.HideTarget();
            queueIndex++;
            if (queueIndex < queue.Count)
            {
                preview = queue[queueIndex]();
                interstitialNote = null;
                view = View.Interstitial;
                SetCursorLocked(false);
                return;
            }

            var rep = RoundReport.Build(roundCm360, roundTrials, roundLabel);
            allReports.Add(rep);
            SetCursorLocked(false);

            if (!inBracket)
            {
                lastBias = tuner.SubmitBiasRound(rep);
                if (firstBiasReport == null)
                {
                    firstBiasReport = rep;
                    firstBias = lastBias;
                }
                lastBracket = null;
                view = View.RoundSummary;
                return;
            }

            blockReports.Add(rep);
            blockIdx++;
            if (blockIdx < blockOrder.Count)
            {
                StartBlock();
                return;
            }
            lastBracket = tuner.SubmitBracketRound(blockReports);
            lastBias = null;
            view = View.RoundSummary;
        }

        bool TimeUp
        {
            get { return (Time.realtimeSinceStartupAsDouble - sessionStart) / 60.0 > MaxSessionMinutes; }
        }

        void ContinueAfterSummary()
        {
            if (tuner.Phase == TunerPhase.Done || TimeUp) Finish();
            else if (tuner.Phase == TunerPhase.BiasSearch) StartBiasRound();
            else StartBracketRound();
        }

        void Finish()
        {
            tuner.Finish();
            finalCm360 = tuner.CurrentCm360;
            var rec = new SessionRecord
            {
                Date = System.DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
                GameId = game.Id,
                Dpi = settings.Dpi,
                StartCm360 = tuner.StartCm360,
                FinalCm360 = finalCm360,
                BiasRounds = tuner.BiasHistory.Count,
                BracketRounds = tuner.BracketHistory.Count,
            };
            if (firstBias != null) rec.Notes.AddRange(firstBias.Diagnostics);
            Storage.AppendHistory(rec);
            history = Storage.LoadHistory();
            settings.LastCm360 = finalCm360;
            Storage.SaveSettings(settings);
            view = View.Results;
            SetCursorLocked(false);
        }

        void ApplyFov()
        {
            cam.fieldOfView = (float)game.VerticalFov();
        }

        static void SetCursorLocked(bool locked)
        {
            Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !locked;
        }

        static bool TryParse(string s, out double v)
        {
            return double.TryParse((s ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v);
        }

        // ------------------------------------------------------------------ GUI

        void OnGUI()
        {
            EnsureStyles();
            guiScale = Screen.height / RefHeight;
            GUI.matrix = Matrix4x4.Scale(new Vector3(guiScale, guiScale, 1f));
            float w = Screen.width / guiScale, h = RefHeight;

            switch (view)
            {
                case View.Setup: DrawSetup(w, h); break;
                case View.Calibrate: DrawCalibrate(w, h); break;
                case View.Interstitial: DrawInterstitial(w, h); break;
                case View.Running: DrawRunning(w, h); break;
                case View.RoundSummary: DrawSummary(w, h); break;
                case View.Results: DrawResults(w, h); break;
            }
        }

        void DrawSetup(float w, float h)
        {
            Panel(w, h, 900, 1010);
            GUILayout.Label("SensFinder", titleStyle);
            GUILayout.Label("Finds your sensitivity for CS2 and Valorant by watching how you miss. Everything happens in this trainer; nothing touches the games.", textStyle);
            GUILayout.Space(16);

            if (!PlayerLook.InputAvailable)
                GUILayout.Label("No mouse found through the Input System. In Unity: Edit > Project Settings > Player > Active Input Handling = \"Input System Package (New)\" or \"Both\".", WarnStyle());

            GUILayout.Label("Game you play", headStyle);
            int idx = game == GameProfile.Valorant ? 1 : 0;
            int newIdx = GUILayout.Toolbar(idx, new[] { "Counter-Strike 2", "Valorant" }, buttonStyle, GUILayout.Height(44));
            if (newIdx != idx)
            {
                game = newIdx == 1 ? GameProfile.Valorant : GameProfile.CS2;
                ApplyFov();
            }

            GUILayout.Space(8);
            GUILayout.BeginHorizontal();
            GUILayout.BeginVertical();
            GUILayout.Label("Mouse DPI", headStyle);
            dpiText = GUILayout.TextField(dpiText, fieldStyle, GUILayout.Width(200), GUILayout.Height(40));
            GUILayout.EndVertical();
            GUILayout.Space(24);
            GUILayout.BeginVertical();
            GUILayout.Label("Current " + (game == GameProfile.CS2 ? "CS2" : "Valorant") + " sensitivity", headStyle);
            sensText = GUILayout.TextField(sensText, fieldStyle, GUILayout.Width(200), GUILayout.Height(40));
            GUILayout.EndVertical();
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            double dpi, sens;
            if (TryParse(dpiText, out dpi) && TryParse(sensText, out sens) && dpi > 0 && sens > 0)
            {
                double cm = game.Cm360(sens, dpi);
                var other = game == GameProfile.CS2 ? GameProfile.Valorant : GameProfile.CS2;
                GUILayout.Label(string.Format(CultureInfo.InvariantCulture,
                    "= {0:0.0} cm/360   |   eDPI {1:0}   |   {2} equivalent: {3}",
                    cm, SensMath.Edpi(sens, dpi), other == GameProfile.CS2 ? "CS2" : "Valorant",
                    other.FormatSens(SensMath.ConvertSens(sens, game, other))), smallStyle);
            }

            GUILayout.Space(8);
            GUILayout.Label("Session length", headStyle);
            int len = GUILayout.Toolbar(settings.Quick ? 0 : 1, new[] { "Quick (~12 min)", "Standard (~25 min)" }, buttonStyle, GUILayout.Height(40));
            settings.Quick = len == 0;

            GUILayout.Space(8);
            GUILayout.Label("Crosshair", headStyle);
            GUILayout.BeginHorizontal();
            int style = GUILayout.Toolbar(Mathf.Clamp(settings.CrosshairStyle, 0, 1), new[] { "Cross", "Dot" }, buttonStyle,
                GUILayout.Height(40), GUILayout.Width(260));
            float dot = settings.DotSize;
            if (style == 1)
            {
                GUILayout.Space(20);
                GUILayout.Label(string.Format(CultureInfo.InvariantCulture, "Size {0:0}px", dot), smallStyle, GUILayout.Width(90), GUILayout.Height(40));
                dot = Mathf.Round(GUILayout.HorizontalSlider(dot, 2f, 12f, GUILayout.Width(200), GUILayout.Height(40)));
            }
            GUILayout.Space(30);
            var preview = GUILayoutUtility.GetRect(60, 40, GUILayout.Width(60), GUILayout.Height(40));
            Fill(preview, new Color(0.32f, 0.34f, 0.38f));
            DrawCrosshairAt(preview.center.x, preview.center.y, style, dot);
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            if (style != settings.CrosshairStyle || !Mathf.Approximately(dot, settings.DotSize))
            {
                settings.CrosshairStyle = style;
                settings.DotSize = dot;
                Storage.SaveSettings(settings);
            }

            if (setupError != null) GUILayout.Label(setupError, WarnStyle());

            GUILayout.Space(16);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Start tuning", buttonStyle, GUILayout.Height(56), GUILayout.Width(300))) StartSession();
            if (GUILayout.Button("Calibration check", buttonStyle, GUILayout.Height(56), GUILayout.Width(260)))
            {
                double d2, s2;
                if (ReadInputs(out d2, out s2))
                {
                    look.DegPerCount = SensMath.DegPerCount(s2, game.Yaw);
                    look.ResetCounters();
                    look.ResetPitch();
                    view = View.Calibrate;
                    SetCursorLocked(true);
                }
            }
            if (GUILayout.Button("Quit", buttonStyle, GUILayout.Height(56), GUILayout.Width(120))) Application.Quit();
            GUILayout.EndHorizontal();

            if (history.Count > 0)
            {
                GUILayout.Space(16);
                GUILayout.Label("Past sessions", headStyle);
                foreach (var rec in history.AsEnumerable().Reverse().Take(5))
                {
                    GUILayout.Label(string.Format(CultureInfo.InvariantCulture,
                        "{0}   {1:0.0} cm/360   CS2 {2}   Valorant {3}   (at {4:0} DPI)",
                        rec.Date, rec.FinalCm360,
                        GameProfile.CS2.FormatSens(GameProfile.CS2.SensFromCm360(rec.FinalCm360, rec.Dpi)),
                        GameProfile.Valorant.FormatSens(GameProfile.Valorant.SensFromCm360(rec.FinalCm360, rec.Dpi)),
                        rec.Dpi), smallStyle);
                }
            }
            GUILayout.EndArea();
        }

        void DrawCalibrate(float w, float h)
        {
            DrawCrosshair(w, h);
            double cm = look.CountsX / settings.Dpi * SensMath.CmPerInch;
            double deg = look.CountsX * look.DegPerCount;
            GUILayout.BeginArea(new Rect(30, 30, 900, 520), GUI.skin.box);
            GUILayout.Label("Calibration check", headStyle);
            GUILayout.Label("360 check: line the crosshair up with the yellow pole, press R, then turn right until the pole is back under the crosshair. 'Turned' should read about 360 and 'Mouse moved' should match the cm/360 below.", smallStyle);
            GUILayout.Label("DPI check: put the mouse against a ruler, press R, slide it exactly 10 cm to the right. 'Measured DPI' should match your mouse's DPI. If it doesn't, use the measured value.", smallStyle);
            GUILayout.Space(8);
            GUILayout.Label(string.Format(CultureInfo.InvariantCulture, "Counts: {0:0}", look.CountsX), textStyle);
            GUILayout.Label(string.Format(CultureInfo.InvariantCulture, "Turned: {0:0.0} deg", deg), textStyle);
            GUILayout.Label(string.Format(CultureInfo.InvariantCulture, "Mouse moved: {0:0.0} cm   (expected for 360: {1:0.0} cm)",
                cm, SensMath.Cm360(look.DegPerCount, 1.0, settings.Dpi)), textStyle);
            GUILayout.Label(string.Format(CultureInfo.InvariantCulture, "Measured DPI if you moved 10 cm: {0:0}",
                System.Math.Abs(look.CountsX) / (10.0 / SensMath.CmPerInch)), textStyle);
            GUILayout.Space(8);
            GUILayout.Label("R = reset   Esc = back", smallStyle);
            GUILayout.EndArea();
        }

        void DrawInterstitial(float w, float h)
        {
            Panel(w, h, 900, 560);
            if (!inBracket)
            {
                GUILayout.Label("Measuring round " + (tuner.BiasHistory.Count + 1), titleStyle);
                GUILayout.Label(string.Format(CultureInfo.InvariantCulture,
                    "Playing at {0:0.0} cm/360 ({1} {2}). The trainer is watching whether you overshoot or undershoot.",
                    roundCm360, game == GameProfile.CS2 ? "CS2" : "Valorant",
                    game.FormatSens(game.SensFromCm360(roundCm360, settings.Dpi))), textStyle);
            }
            else
            {
                GUILayout.Label(string.Format("Comparison block {0} of {1}", blockIdx + 1, blockOrder.Count), titleStyle);
                GUILayout.Label("Each block uses a slightly different sensitivity, hidden so it can't sway you. Just play normally.", textStyle);
            }
            GUILayout.Space(12);

            var next = preview;
            if (next != null)
            {
                GUILayout.Label(string.Format("Drill {0} of {1}: {2}", queueIndex + 1, queue.Count, next.Name), headStyle);
                GUILayout.Label(DrillHelp(next.Kind), textStyle);
            }
            if (interstitialNote != null) GUILayout.Label(interstitialNote, WarnStyle());

            GUILayout.FlexibleSpace();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Start  (Space)", buttonStyle, GUILayout.Height(56), GUILayout.Width(300))) StartDrill();
            if (GUILayout.Button("Quit to menu", buttonStyle, GUILayout.Height(56), GUILayout.Width(220)))
            {
                view = View.Setup;
            }
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        static string DrillHelp(DrillKind kind)
        {
            switch (kind)
            {
                case DrillKind.Flick:
                    return "Targets pop up at different distances. Flick to each one and click, like you would in a match. Don't slow down to be careful.";
                case DrillKind.Micro:
                    return "Small, head-sized targets close to your crosshair. Adjust onto each one and click.";
                default:
                    return "Keep your crosshair on the strafing target (it turns green when you're on it). No need to click.";
            }
        }

        void DrawRunning(float w, float h)
        {
            DrawCrosshair(w, h);
            if (drill == null) return;
            GUI.Label(new Rect(24, 16, 700, 40),
                string.Format("{0}  {1}/{2}", drill.Name, Mathf.Min(drill.TrialNumber + 1, drill.TotalTrials), drill.TotalTrials), smallStyle);
            GUI.Label(new Rect(24, 44, 700, 40), "Esc: stop and restart this drill", smallStyle);
        }

        void DrawSummary(float w, float h)
        {
            Panel(w, h, 1000, 820);
            if (lastBias != null) DrawBiasSummary();
            else if (lastBracket != null) DrawBracketSummary();

            GUILayout.FlexibleSpace();
            string next = tuner.Phase == TunerPhase.Done || TimeUp ? "See results"
                : tuner.Phase == TunerPhase.BiasSearch ? "Next measuring round"
                : "Start comparison blocks";
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(next, buttonStyle, GUILayout.Height(56), GUILayout.Width(340))) ContinueAfterSummary();
            if (tuner.Phase != TunerPhase.Done && GUILayout.Button("Stop and use current value", buttonStyle, GUILayout.Height(56), GUILayout.Width(360)))
                Finish();
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        void DrawBiasSummary()
        {
            var d = lastBias;
            var rep = allReports[allReports.Count - 1];
            GUILayout.Label("Measuring round " + d.Round + " results", titleStyle);

            if (Stats.IsFinite(d.CombinedRatio))
            {
                string kind = d.CombinedRatio > 1 ? "past" : "short of";
                GUILayout.Label(string.Format(CultureInfo.InvariantCulture,
                    "Your first movement landed at {0:0}% of the way to the target ({1:0}%-{2:0}% likely range): {3}.",
                    d.CombinedRatio * 100, d.CiLow * 100, d.CiHigh * 100,
                    d.Significant ? "consistently " + kind + " it" : "no consistent over/undershoot"), textStyle);
            }

            if (d.Applied)
                GUILayout.Label(string.Format(CultureInfo.InvariantCulture,
                    "Sensitivity adjusted: {0:0.0} -> {1:0.0} cm/360 ({2:+0;-0}% sens).",
                    d.InputCm360, d.NewCm360, (d.SensMultiplier - 1) * 100), headStyle);
            else
                GUILayout.Label("No change needed from over/undershoot. Next, blind comparison blocks check nearby values.", headStyle);

            GUILayout.Space(8);
            foreach (var note in d.Diagnostics) GUILayout.Label("- " + note, textStyle);

            GUILayout.Space(8);
            GUILayout.Label(StatLine(rep), smallStyle);
            var rect = GUILayoutUtility.GetRect(900, 220);
            DrawRatioChart(rect, rep);
        }

        void DrawBracketSummary()
        {
            var d = lastBracket;
            GUILayout.Label("Comparison round " + d.Round + " results", titleStyle);
            string[] names = { "slower", "middle", "faster" };
            double maxAbs = 1e-9;
            foreach (double s in d.Scores) maxAbs = System.Math.Max(maxAbs, System.Math.Abs(s));
            for (int i = 0; i < d.Multipliers.Length; i++)
            {
                var r = GUILayoutUtility.GetRect(900, 44);
                string label = string.Format(CultureInfo.InvariantCulture, "{0} ({1:+0;-0;0}%)  {2:0.0} cm/360",
                    names[i], (d.Multipliers[i] - 1) * 100, d.CenterCm360 / d.Multipliers[i]);
                GUI.Label(new Rect(r.x, r.y, 360, r.height), label, smallStyle);
                float mid = r.x + 360 + 260;
                float len = (float)(d.Scores[i] / maxAbs) * 240f;
                var bar = len >= 0 ? new Rect(mid, r.y + 10, len, 24) : new Rect(mid + len, r.y + 10, -len, 24);
                Fill(new Rect(mid - 1, r.y + 4, 2, 36), new Color(1, 1, 1, 0.5f));
                Fill(bar, len >= 0 ? new Color(0.3f, 0.85f, 0.45f) : new Color(0.9f, 0.4f, 0.35f));
            }
            GUILayout.Space(8);
            GUILayout.Label(string.Format(CultureInfo.InvariantCulture,
                "You played best around {0:+0;-0;0}% of the middle value. New center: {1:0.0} cm/360.",
                (d.ChosenMultiplier - 1) * 100, d.NewCm360), headStyle);
            if (d.Converged) GUILayout.Label("That's settled: the best value barely moved.", textStyle);
            else if (!d.VertexInside) GUILayout.Label("The best block was at the edge, so the next round looks further in that direction.", textStyle);
            else GUILayout.Label("Narrowing in around the new value.", textStyle);
            if (blockReports != null && blockReports.Count > 0)
                GUILayout.Label(StatLine(blockReports[blockReports.Count - 1]), smallStyle);
        }

        string StatLine(RoundReport rep)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Flicks: {0:0}% shots hit, {1:0.00}s to kill   |   Micro: {2:0}% hit, {3:0.0} wobbles   |   Tracking: {4:0}% on target",
                Pct(rep.Flick.HitRate), rep.Flick.TimeToHit.Mean, Pct(rep.Micro.HitRate),
                rep.Micro.Oscillations.Mean, Pct(rep.Tracking.OnTarget.Mean));
        }

        static double Pct(double v)
        {
            return Stats.IsFinite(v) ? v * 100 : 0;
        }

        void DrawResults(float w, float h)
        {
            Panel(w, h, 1100, 960);
            GUILayout.Label("Your sensitivity", titleStyle);
            GUILayout.Label(string.Format(CultureInfo.InvariantCulture, "{0:0.0} cm/360", finalCm360), bigStyle);
            double change = (tuner.StartCm360 / finalCm360 - 1) * 100;
            GUILayout.Label(string.Format(CultureInfo.InvariantCulture,
                "Started at {0:0.0} cm/360, so that's {1:+0;-0;0}% {2} sensitivity, at {3:0} DPI.",
                tuner.StartCm360, change, change >= 0 ? "more" : "less", settings.Dpi), textStyle);
            GUILayout.Space(10);

            foreach (var p in GameProfile.All)
            {
                double s = p.SensFromCm360(finalCm360, settings.Dpi);
                GUILayout.BeginHorizontal();
                GUILayout.Label(string.Format(CultureInfo.InvariantCulture, "{0}:  {1}   (eDPI {2:0})",
                    p.Name, p.FormatSens(s), SensMath.Edpi(p.RoundSens(s), settings.Dpi)), headStyle, GUILayout.Width(560));
                if (GUILayout.Button("Copy", buttonStyle, GUILayout.Height(38), GUILayout.Width(110)))
                {
                    GUIUtility.systemCopyBuffer = p == GameProfile.CS2 ? "sensitivity " + p.FormatSens(s) : p.FormatSens(s);
                    copiedNote = "Copied " + p.Name + " value.";
                }
                GUILayout.EndHorizontal();
                GUILayout.Label(p.ApplyInstructions(s), smallStyle);
            }
            if (copiedNote != null) GUILayout.Label(copiedNote, smallStyle);

            if (firstBiasReport != null)
            {
                GUILayout.Space(10);
                GUILayout.Label("How you missed at your starting sensitivity", headStyle);
                var rect = GUILayoutUtility.GetRect(1000, 200);
                DrawRatioChart(rect, firstBiasReport);
                if (firstBias != null)
                    foreach (var note in firstBias.Diagnostics) GUILayout.Label("- " + note, smallStyle);
            }

            GUILayout.Space(8);
            GUILayout.Label("Give a new value a few days before judging it, and re-run every couple of weeks. The trainer matches each game's default FOV and rotation math, so the feel carries over 1:1.", smallStyle);

            GUILayout.FlexibleSpace();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Export CSV", buttonStyle, GUILayout.Height(52), GUILayout.Width(220)))
                exportPath = Storage.WriteExport(CsvExport.Build(allReports));
            if (GUILayout.Button("Back to menu", buttonStyle, GUILayout.Height(52), GUILayout.Width(220)))
            {
                var p = game;
                sensText = p.FormatSens(p.SensFromCm360(finalCm360, settings.Dpi));
                view = View.Setup;
            }
            GUILayout.EndHorizontal();
            if (exportPath != null) GUILayout.Label("Saved: " + exportPath, smallStyle);
            GUILayout.EndArea();
        }

        /// <summary>Bars per flick distance plus micro: up = overshoot, down = undershoot, with 95% CI whiskers.</summary>
        void DrawRatioChart(Rect r, RoundReport rep)
        {
            var items = new List<KeyValuePair<string, Summary>>();
            foreach (var b in rep.Flick.Buckets)
                items.Add(new KeyValuePair<string, Summary>(b.Distance.ToString("0", CultureInfo.InvariantCulture) + " deg", b.Ratio));
            if (rep.Micro.Ratio.N > 0) items.Add(new KeyValuePair<string, Summary>("micro", rep.Micro.Ratio));
            if (items.Count == 0) return;

            Fill(r, new Color(0, 0, 0, 0.25f));
            const double range = 0.4; // chart spans 60%..140%
            float top = r.y + 22, bottom = r.yMax - 30;
            float mid = (top + bottom) / 2f;
            float half = (bottom - top) / 2f;
            Fill(new Rect(r.x, mid, r.width, 1), new Color(1, 1, 1, 0.6f));
            GUI.Label(new Rect(r.x + 6, top - 22, 300, 22), "overshoot", smallStyle);
            GUI.Label(new Rect(r.x + 6, bottom - 4, 300, 22), "undershoot", smallStyle);

            float slot = (r.width - 140) / items.Count;
            for (int i = 0; i < items.Count; i++)
            {
                var s = items[i].Value;
                float cx = r.x + 130 + slot * (i + 0.5f);
                if (s.N > 0 && Stats.IsFinite(s.Mean))
                {
                    float y = mid - (float)(Stats.Clamp(s.Mean - 1, -range, range) / range) * half;
                    var bar = y < mid ? new Rect(cx - 18, y, 36, mid - y) : new Rect(cx - 18, mid, 36, y - mid);
                    Fill(bar, s.Mean > 1 ? new Color(0.95f, 0.45f, 0.35f) : new Color(0.35f, 0.6f, 0.95f));
                    if (Stats.IsFinite(s.CiLow) && Stats.IsFinite(s.CiHigh))
                    {
                        float y1 = mid - (float)(Stats.Clamp(s.CiHigh - 1, -range, range) / range) * half;
                        float y2 = mid - (float)(Stats.Clamp(s.CiLow - 1, -range, range) / range) * half;
                        Fill(new Rect(cx - 1, y1, 2, y2 - y1), Color.white);
                    }
                    GUI.Label(new Rect(cx - 40, y < mid ? y - 22 : y + 2, 80, 22),
                        string.Format(CultureInfo.InvariantCulture, "{0:+0;-0;0}%", (s.Mean - 1) * 100), smallStyle);
                }
                GUI.Label(new Rect(cx - 45, r.yMax - 26, 90, 24), items[i].Key, smallStyle);
            }
        }

        void DrawCrosshair(float w, float h)
        {
            DrawCrosshairAt(w / 2f, h / 2f, settings.CrosshairStyle, settings.DotSize);
        }

        static readonly Color CrosshairColor = new Color(0.3f, 1f, 0.4f);
        Texture2D dotTexture;

        void DrawCrosshairAt(float cx, float cy, int style, float dotSize)
        {
            if (style == 1)
            {
                if (dotTexture == null) dotTexture = MakeDotTexture();
                float outline = dotSize + 2f;
                DrawTinted(new Rect(cx - outline / 2, cy - outline / 2, outline, outline), dotTexture, new Color(0, 0, 0, 0.7f));
                DrawTinted(new Rect(cx - dotSize / 2, cy - dotSize / 2, dotSize, dotSize), dotTexture, CrosshairColor);
                return;
            }
            const float gap = 4, len = 9, th = 2;
            Fill(new Rect(cx - th / 2, cy - gap - len, th, len), CrosshairColor);
            Fill(new Rect(cx - th / 2, cy + gap, th, len), CrosshairColor);
            Fill(new Rect(cx - gap - len, cy - th / 2, len, th), CrosshairColor);
            Fill(new Rect(cx + gap, cy - th / 2, len, th), CrosshairColor);
        }

        static void DrawTinted(Rect r, Texture tex, Color c)
        {
            var old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, tex);
            GUI.color = old;
        }

        /// <summary>White anti-aliased disc; tinted when drawn.</summary>
        static Texture2D MakeDotTexture()
        {
            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var px = new Color32[size * size];
            float r = size / 2f;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float d = Mathf.Sqrt((x + 0.5f - r) * (x + 0.5f - r) + (y + 0.5f - r) * (y + 0.5f - r));
                    byte a = (byte)(Mathf.Clamp01(r - d) * 255);
                    px[y * size + x] = new Color32(255, 255, 255, a);
                }
            tex.SetPixels32(px);
            tex.Apply();
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            return tex;
        }

        static void Fill(Rect r, Color c)
        {
            var old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = old;
        }

        void Panel(float w, float h, float pw, float ph)
        {
            pw = Mathf.Min(pw, w - 40);
            var rect = new Rect((w - pw) / 2f, (h - ph) / 2f, pw, ph);
            Fill(rect, new Color(0.08f, 0.09f, 0.11f, 0.92f));
            GUILayout.BeginArea(new Rect(rect.x + 28, rect.y + 24, rect.width - 56, rect.height - 48));
        }

        GUIStyle warnStyle;

        GUIStyle WarnStyle()
        {
            if (warnStyle == null)
            {
                warnStyle = new GUIStyle(textStyle);
                warnStyle.normal.textColor = new Color(1f, 0.7f, 0.3f);
            }
            return warnStyle;
        }

        void EnsureStyles()
        {
            if (titleStyle != null) return;
            titleStyle = new GUIStyle(GUI.skin.label) { fontSize = 34, fontStyle = FontStyle.Bold, wordWrap = true };
            headStyle = new GUIStyle(GUI.skin.label) { fontSize = 22, fontStyle = FontStyle.Bold, wordWrap = true };
            textStyle = new GUIStyle(GUI.skin.label) { fontSize = 20, wordWrap = true };
            smallStyle = new GUIStyle(GUI.skin.label) { fontSize = 16, wordWrap = true };
            bigStyle = new GUIStyle(GUI.skin.label) { fontSize = 56, fontStyle = FontStyle.Bold };
            buttonStyle = new GUIStyle(GUI.skin.button) { fontSize = 20 };
            fieldStyle = new GUIStyle(GUI.skin.textField) { fontSize = 22, alignment = TextAnchor.MiddleLeft };
            foreach (var s in new[] { titleStyle, headStyle, textStyle, smallStyle, bigStyle })
                s.normal.textColor = new Color(0.93f, 0.94f, 0.96f);
            bigStyle.normal.textColor = new Color(0.4f, 1f, 0.55f);
        }
    }
}
