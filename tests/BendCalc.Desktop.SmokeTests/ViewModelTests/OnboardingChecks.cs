using BendCalc.Desktop.Presentation;

internal static partial class Program
{
    static void OnboardingChecks()
    {
        var current = new Workspace();
        current.Dimensions.Single(f => f.Key == "H").Text = "61";
        var currentLength = current.Drawing.Model?.Length;
        var t = new BracketPractice();
        Check(t.Submit("", "3", "50", "80").Field == 0, "Empty diameter");
        Check(t.Submit("6", "3,", "50", "80").Field == 1, "Incomplete radius");
        Check(t.Submit("6", "3", "0", "80").Field == 2, "Zero leg");
        Check(t.Submit("6", "3", "50", "-80").Field == 3, "Negative bridge");
        var different = t.Submit("6", "3", "51", "78");
        Check(!different.Completed, "A different geometry with the same length cannot validate the exercise");
        var larger = t.Submit("6", "3", "60", "80");
        Near(218.849555921539, larger.Length);
        Check(!larger.Completed, "Incorrect dimensions completed exercise");
        var exact = t.Submit("6,0", "3.00", "50", "8e1");
        Check(exact.Completed, "Equivalent numeric values rejected");
        Near(198.849555921539, exact.Length);
        Check(current.Drawing.Model?.Length == currentLength && current.IsDirty, "Training changed the working project");

        var temp = Path.Combine(Path.GetTempPath(), "BendCalc-Practice-" + Guid.NewGuid().ToString("N"));
        try
        {
            var state = new OnboardingState(temp);
            Check(!state.HasSeen, "First run must offer training");
            Check(state.TryRemember() && state.HasSeen, "Completion or skip must persist");
            Check(new OnboardingState(temp).HasSeen, "Dismissal did not survive restart");
            Check(state.TryRemember(), "Repeating must be safe");
            Check(!new OnboardingState("relative-path").TryRemember(), "Training must not write beside the working project");
            var bad = Path.Combine(temp, "ordinary-file");
            File.WriteAllText(bad, "not a directory");
            Check(!new OnboardingState(bad).TryRemember(), "Write independently of app startup");
        }
        finally { if (Directory.Exists(temp)) Directory.Delete(temp, true); }
    }
}
