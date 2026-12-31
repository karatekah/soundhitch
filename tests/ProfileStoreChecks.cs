using System.Text.Json;
using SoundHitch;

internal static class ProfileStoreChecks
{
    internal static void Run()
    {
        var directory = Directory.CreateTempSubdirectory("SoundHitch-Profiles-");
        string file = Path.Combine(directory.FullName, "profiles.json");
        ProfileStore Reopen() => ProfileStore.Load(directory.FullName,
            () => throw new Exception("Existing profiles must not fall back to legacy settings."));
        try
        {
            var legacy = new RoutingProfile("Default", new() { ["Display A"] = "hdmi" }, new() { ["App.exe"] = null });
            var store = ProfileStore.Load(directory.FullName, () => legacy);
            if (File.Exists(file) || store.Active.Name != "Default" || store.Active.Assignments["display a"] != "hdmi" ||
                store.Active.Exceptions["APP.EXE"] != null)
                throw new Exception("Legacy settings must be available before the first write.");

            Expect<InvalidOperationException>(() => store.Delete("Default"));
            Expect<ArgumentException>(() => store.Create("   "));
            Expect<ArgumentException>(() => store.Create(new string('a', 51)));
            Expect<ArgumentException>(() => store.Create(" default "));
            Expect<ArgumentException>(() => store.Switch("Missing"));
            if (File.Exists(file)) throw new Exception("Rejected operations must not write profiles.");

            store.Duplicate("DEFAULT", "  Work  ");
            if (store.Active.Name != "Work" || store.Active.Assignments["display a"] != "hdmi" ||
                store.Active.Exceptions["app.exe"] != null ||
                ReferenceEquals(store.Active.Assignments, store.Profiles[0].Assignments) ||
                ReferenceEquals(store.Active.Exceptions, store.Profiles[0].Exceptions))
                throw new Exception("A duplicate must be active with independent rules.");

            var assignments = new Dictionary<string, string?> { ["Display A"] = null };
            var exceptions = new Dictionary<string, string?> { ["App.exe"] = "headphones" };
            store.SaveAssignments(assignments);
            store.SaveExceptions(exceptions);
            assignments.Clear();
            exceptions.Clear();
            if (store.Active.Assignments["DISPLAY A"] != null || store.Active.Exceptions["app.exe"] != "headphones")
                throw new Exception("Editing a form after saving must not change stored rules.");

            store.Rename("Work", "WORK");
            store.Rename("Default", "Home");
            Expect<ArgumentException>(() => store.Rename("Home", "work"));
            store = Reopen();
            if (store.Active.Name != "WORK" || store.Active.Assignments["display a"] != null ||
                store.Active.Exceptions["APP.EXE"] != "headphones")
                throw new Exception("Renames must preserve selection and rules after relaunch.");

            store.Create("Gaming");
            if (store.Active.Name != "Gaming" || store.Active.Assignments.Count != 0 || store.Active.Exceptions.Count != 0)
                throw new Exception("A new profile must start empty.");
            store.Switch("home");
            store = Reopen();
            if (store.Active.Name != "Home" || store.Active.Assignments["display a"] != "hdmi" ||
                store.Active.Exceptions["app.exe"] != null)
                throw new Exception("Switching must restore the original display rules and app exceptions.");

            using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                ExpectWriteFailure(() => store.Switch("Gaming"));
                ExpectWriteFailure(() => store.SaveAssignments(new()));
            }
            if (store.Active.Name != "Home" || store.Active.Assignments.Count != 1 || Reopen().Active.Name != "Home")
                throw new Exception("Failed writes must leave the profile and its rules intact.");

            store.Delete("Gaming");
            if (store.Active.Name != "Home") throw new Exception("Deleting an inactive profile changed the selection.");
            store.Delete("Home");
            store = Reopen();
            if (store.Profiles.Count != 1 || store.Active.Name != "WORK")
                throw new Exception("Deleting the active profile must select a remaining profile.");

            foreach (string invalid in new[]
            {
                "{", "null", "{}", """{"Active":"A","Profiles":[]}""",
                """{"Active":"A","Profiles":[null]}""",
                """{"Active":"A","Profiles":[{"Name":"A","Assignments":{}}]}""",
                """{"Active":"B","Profiles":[{"Name":"A","Assignments":{},"Exceptions":{}}]}""",
                """{"Active":"A","Profiles":[{"Name":"A","Assignments":{"x":null,"X":null},"Exceptions":{}}]}""",
                """{"Active":"A","Profiles":[{"Name":"A","Assignments":{},"Exceptions":{}},{"Name":"a","Assignments":{},"Exceptions":{}}]}"""
            })
            {
                File.WriteAllText(file, invalid);
                Expect<JsonException>(() => Reopen());
                if (File.ReadAllText(file) != invalid) throw new Exception("Malformed settings were overwritten.");
            }
            Console.WriteLine("Profile store checks passed.");
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static void ExpectWriteFailure(Action action)
    {
        try { action(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return; }
        throw new Exception("Writing a locked profile file must fail.");
    }

    private static void Expect<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new Exception($"Expected {typeof(T).Name}.");
    }
}
