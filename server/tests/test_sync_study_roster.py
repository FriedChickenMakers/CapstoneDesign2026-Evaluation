from server.sync_study_roster import reconcile
from server.tests import test_rolling_study as fixtures


class RosterSyncTest(fixtures.unittest.TestCase):
    def test_refresh_rejects_invalid_input_and_preserves_started_assignments(self):
        env = fixtures.RollingStudyTests()
        env.setUp()
        self.addCleanup(env.doCleanups)
        env.start("approved-codes")
        first, second = [env.code(i)["participant_code"] for i in range(2)]
        self.assertEqual(reconcile(env.db,"test-roll",[first,second,"ZZZZ"],env.now)["approved"],2)
        with self.assertRaises(ValueError):
            reconcile(env.db,"test-roll",[first,''],env.now)
        env.record(0)
        self.assertEqual(reconcile(env.db,"test-roll",[first],env.now)["new_assignments"],1)
        original = env.code(0)["study"]
        env.record(1)
        self.assertNotIn("study",env.code(1))
        self.assertEqual(reconcile(env.db,"test-roll",[first,second],env.now)["new_assignments"],1)
        self.assertEqual(reconcile(env.db,"test-roll",[first,second],env.now)["new_assignments"],0)
        self.assertEqual(env.code(0)["study"], original)
