using SoundHitch;

internal static class RoutingStateChecks
{
    internal static void Run()
    {
        var directory = Directory.CreateTempSubdirectory("SoundHitch-");
        string path = Path.Combine(directory.FullName, "routing.json");
        RoutingState Open(bool rules = true, bool loaded = true) => new(directory.FullName, rules, loaded);
        try
        {
            var state = Open();
            if (state.Active || !state.Remember || state.Warning != null || File.Exists(path))
                throw new Exception("An upgrade must start paused without modifying settings.");

            state.SetActive(true);
            if (!Open().Active || Open(loaded: false).Active || !Open().Active)
                throw new Exception("Unreadable rules must prevent resume without losing the last choice.");
            state = Open();
            state.SetActive(false);
            if (Open().Active) throw new Exception("Pause must persist immediately.");

            state.SetActive(true);
            state.SetRemember(false);
            if (!state.Active || Open().Active || Open().Remember)
                throw new Exception("Opting out should affect the next launch only.");
            state.SetActive(false);
            state.SetActive(true);
            if (Open().Active) throw new Exception("Starting routing must respect the opt-out.");
            state.SetRemember(true);
            if (!Open().Active) throw new Exception("Opting in must capture the current state.");
            if (Open(rules: false).Active || Open().Active)
                throw new Exception("Removing every rule must clear automatic resume.");

            foreach (var invalid in new[]
            {
                "{", "null", """{"Active":true}""", """{"Active":"yes","Remember":true}""",
                """{"Remember":true,"Active":false,"Active":true}""",
                """{"Remember":false,"Remember":true,"Active":true}"""
            })
            {
                File.WriteAllText(path, invalid);
                state = Open();
                if (state.Active || state.Warning == null || File.ReadAllText(path) != invalid)
                    throw new Exception("Broken settings must start paused without overwriting the file.");
            }
            state.SetActive(true);
            if (state.Warning != null || !Open().Active) throw new Exception("Explicit start must repair state.");

            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                state.SetRemember(false);
                if (!state.Remember || state.Warning == null) throw new Exception("Failed opt-out must be visible.");
                state.SetActive(false);
                if (state.Active || state.Warning == null) throw new Exception("A write error must not block pause.");
            }
            if (!Open().Active) throw new Exception("Failed save damaged the previous file.");
            state.SetActive(false);
            if (Open().Active || state.Warning != null) throw new Exception("Persistence did not recover.");
            Console.WriteLine("Routing state checks passed.");
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
