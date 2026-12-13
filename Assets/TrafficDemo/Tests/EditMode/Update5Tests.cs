using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;

namespace TrafficDemo.Tests
{
    // Update 5: timer format and colours, guidance-arrow direction maths, relative road names, emergency colours, new texts.
    public class Update5Tests
    {
        [Test] public void Timer_FormatsMinutesAndSeconds()
        {
            Assert.AreEqual("03:00", TimerDisplay.Format(180));
            Assert.AreEqual("02:45", TimerDisplay.Format(165));
            Assert.AreEqual("02:45", TimerDisplay.Format(164.2), "counts up to the next whole second");
            Assert.AreEqual("01:00", TimerDisplay.Format(59.01));
            Assert.AreEqual("00:10", TimerDisplay.Format(9.2));
            Assert.AreEqual("00:00", TimerDisplay.Format(0));
            Assert.AreEqual("00:00", TimerDisplay.Format(-3));
        }

        [Test] public void Timer_Colours_WhiteAmberRed()
        {
            Assert.AreEqual(TimerDisplay.White, TimerDisplay.ColourFor(165));
            Assert.AreEqual(TimerDisplay.White, TimerDisplay.ColourFor(30.5));
            Assert.AreEqual(TimerDisplay.Amber, TimerDisplay.ColourFor(30));
            Assert.AreEqual(TimerDisplay.Amber, TimerDisplay.ColourFor(10.4));
            Assert.AreEqual(TimerDisplay.Red, TimerDisplay.ColourFor(10));
            Assert.AreEqual(TimerDisplay.Red, TimerDisplay.ColourFor(0.3));
        }

        [Test] public void EmergencyCountdown_ColourBands()
        {
            Assert.AreEqual(EmergencyBadge.Yellow, EmergencyBadge.ColourFor(5.0, 0));
            Assert.AreEqual(EmergencyBadge.Yellow, EmergencyBadge.ColourFor(3.01, 0));
            Assert.AreEqual(EmergencyBadge.Orange, EmergencyBadge.ColourFor(3.0, 0));
            Assert.AreEqual(EmergencyBadge.Orange, EmergencyBadge.ColourFor(1.51, 0));
            Assert.AreEqual(EmergencyBadge.Red, EmergencyBadge.ColourFor(1.5, 0));
            Assert.AreEqual(EmergencyBadge.Red, EmergencyBadge.ColourFor(0.9, 0.1f));
        }

        static TutorialGuide.Cue Cue(float headYaw, Vector3 target, out float angle, bool preferRight = true) =>
            TutorialGuide.Direction(new Vector3(0, 1.7f, 0), Quaternion.Euler(0, headYaw, 0), target, 28f, out angle, preferRight);

        [Test] public void Guide_Direction_AheadSidesUpBehind()
        {
            Assert.AreEqual(TutorialGuide.Cue.Visible, Cue(0, new Vector3(1, 1.7f, 20), out _));
            Assert.AreEqual(TutorialGuide.Cue.Right, Cue(0, new Vector3(20, 1.7f, 2), out var a)); Assert.AreEqual(0f, a, 10f);
            Assert.AreEqual(TutorialGuide.Cue.Left, Cue(0, new Vector3(-20, 1.7f, 2), out a)); Assert.AreEqual(180f, Mathf.Abs(a), 10f);
            Assert.AreEqual(TutorialGuide.Cue.Up, Cue(0, new Vector3(0, 30f, 5), out a)); Assert.AreEqual(90f, a, 10f);
            // behind: the shorter turn, and dead astern keeps the side it already showed (no flip-flop)
            Assert.AreEqual(TutorialGuide.Cue.Left, Cue(0, new Vector3(-4, 1.7f, -20), out _));
            Assert.AreEqual(TutorialGuide.Cue.Right, Cue(0, new Vector3(4, 1.7f, -20), out _));
            Assert.AreEqual(TutorialGuide.Cue.Right, Cue(0, new Vector3(0.3f, 1.7f, -20), out _, true));
            Assert.AreEqual(TutorialGuide.Cue.Left, Cue(0, new Vector3(0.3f, 1.7f, -20), out _, false));
        }

        [Test] public void Guide_Direction_FollowsTheHeadThrough90_180_360()
        {
            var south = new Vector3(0.5f, 1.2f, -30f);   // a car coming from the south road
            Assert.That(Cue(0, south, out _), Is.EqualTo(TutorialGuide.Cue.Right).Or.EqualTo(TutorialGuide.Cue.Left), "behind at 0°");
            Assert.AreEqual(TutorialGuide.Cue.Right, Cue(90, south, out _), "looking east: south is on the right");
            Assert.AreEqual(TutorialGuide.Cue.Visible, Cue(180, south, out _), "looking south: in view");
            Assert.AreEqual(TutorialGuide.Cue.Left, Cue(270, south, out _), "looking west: south is on the left");
            Assert.AreEqual(Cue(0, south, out _, true), Cue(360, south, out _, true), "a full turn is the same as none");
            Assert.AreEqual(TutorialGuide.Cue.Right, Cue(-270, south, out _), "-270 = +90");
        }

        [Test] public void Roads_AreNamedRelativeToTheView_NotByCompass()
        {
            Assert.AreEqual("road_ahead", Loc.RelativeKey(Approach.North, 0));
            Assert.AreEqual("road_behind", Loc.RelativeKey(Approach.South, 0));
            Assert.AreEqual("road_right", Loc.RelativeKey(Approach.East, 0));
            Assert.AreEqual("road_left", Loc.RelativeKey(Approach.West, 0));
            Assert.AreEqual("road_left", Loc.RelativeKey(Approach.North, 90), "looking east, north is on the left");
            Assert.AreEqual("road_ahead", Loc.RelativeKey(Approach.West, 270));
            Assert.AreEqual("road_ahead", Loc.RelativeKey(Approach.North, 360));
        }

        static readonly Regex Cardinal = new Regex(@"\b(NORTH|SOUTH|EAST|WEST|North|South|East|West|NORD|SUD|OUEST|NOORD|ZUID|OOST|N/S|E/W)\b");

        [Test] public void NoCompassWords_InAnyPlayerFacingText_AllLanguages()
        {
            var keep = Loc.Current;
            try
            {
                foreach (Loc.Lang l in System.Enum.GetValues(typeof(Loc.Lang)))
                {
                    Loc.Current = l;
                    foreach (var k in Loc.Keys)
                        Assert.IsFalse(Cardinal.IsMatch(Loc.T(k)), $"{k}/{l}: '{Loc.T(k)}'");
                }
            }
            finally { Loc.Current = keep; }
        }

        [Test] public void NewTexts_InEnglishFrenchDutch_FitTheirPanels()
        {
            var keep = Loc.Current;
            try
            {
                foreach (var k in new[] { "tut_guided_distracted", "tut_guided_ambulance", "timer_label", "road_ahead", "road_behind", "road_left", "road_right" })
                {
                    var texts = System.Enum.GetValues(typeof(Loc.Lang)).Cast<Loc.Lang>().Select(l => { Loc.Current = l; return Loc.T(k); }).ToArray();
                    Assert.IsTrue(texts.All(t => !string.IsNullOrEmpty(t) && t != k), k);
                    Assert.AreEqual(3, texts.Distinct().Count(), $"{k}: three different languages");
                    Assert.IsTrue(texts.All(t => t.Length <= 64), $"{k}: short enough for two lines of the instruction panel");
                }
                Loc.Current = Loc.Lang.EN; Assert.AreEqual("Bring your hand to your mouth to whistle.", Loc.T("tut_guided_distracted"));
                Assert.AreEqual("Stop the other vehicles and give the ambulance priority.", Loc.T("tut_guided_ambulance"));
                Assert.AreEqual("LESSON 6/6", Loc.T("tut_lesson", 6));
                Loc.Current = Loc.Lang.NL; Assert.AreEqual("Breng je hand naar je mond om te fluiten.", Loc.T("tut_guided_distracted"));
                Loc.Current = Loc.Lang.FR; Assert.AreEqual("Arrêtez les autres véhicules et laissez passer l'ambulance.", Loc.T("tut_guided_ambulance"));
            }
            finally { Loc.Current = keep; }
        }

        [Test] public void GuidedLessons_OneSuccessEach_OthersThree()
        {
            Assert.AreEqual(1, TutorialController.RepsNeededFor(TutorialController.Lesson.DistractedGuided));
            Assert.AreEqual(1, TutorialController.RepsNeededFor(TutorialController.Lesson.AmbulanceGuided));
            foreach (var l in new[] { TutorialController.Lesson.Whistle, TutorialController.Lesson.VerticalStop, TutorialController.Lesson.Horizontal, TutorialController.Lesson.PointBeckon, TutorialController.Lesson.PalmStop })
                Assert.AreEqual(3, TutorialController.RepsNeededFor(l), l.ToString());
            var tut = new TutorialController(); tut.Restart();
            while (tut.Current != TutorialController.Lesson.DistractedGuided) tut.Skip();
            Assert.IsTrue(tut.Guided);
            tut.ObjectiveReached(); Assert.AreEqual(TutorialController.Lesson.DistractedGuided, tut.Current, "the ambulance objective does not count in the distracted lesson");
        }
    }
}
