"""Resource limits for the independent client. No GPU or driver required."""
import unittest
from unittest.mock import Mock

from vram_budget import Budget


class BudgetTests(unittest.TestCase):
    def test_idle_cache_and_fresh_decisions(self):
        probe = Mock(side_effect=[13, 1.9, 10])
        budget = Budget(probe)
        self.assertEqual(budget.read(1), 13)
        self.assertEqual(budget.read(2.9), 13)
        self.assertEqual(budget.read(2.95, fresh=True), 1.9)
        self.assertEqual(budget.read(5), 10)
        self.assertEqual(probe.call_count, 3)

    def test_unavailable_sensor_is_not_zero(self):
        probe = Mock(side_effect=[None, OSError(), -2, float('inf'), float('nan'), 0])
        budget = Budget(probe)
        for t in range(5):
            self.assertIsNone(budget.read(t, fresh=True))
        self.assertTrue(budget.permits(None, '4b'))
        self.assertFalse(budget.permits(budget.read(5, fresh=True), '4b'))

    def test_headroom_depends_on_residency_and_cold_asr(self):
        for size, need in [('4b', 5), ('7b', 7.5), ('14b', 12)]:
            self.assertFalse(Budget.permits(need - .1, size))
            self.assertTrue(Budget.permits(need, size))
            self.assertFalse(Budget.permits(need, size, speech_needed=1.25))
            self.assertTrue(Budget.permits(2, size, loaded=True))
            self.assertFalse(Budget.permits(1.99, size, loaded=True))
        self.assertTrue(Budget.permits(0, 'api'))

    def test_pressure_and_frequency(self):
        for free, expected in [(None, [60, 180, 300]), (8, [60, 180, 300]),
                               (4, [60, 60, 60]), (3.9, [0, 0, 0])]:
            self.assertEqual([Budget.retention(free, t, 'adaptive') for t in (300, 900, 1800)], expected)
        self.assertEqual(Budget.retention(None, 900, 'balanced'), 300)
        self.assertEqual(Budget.retention(15, 300, 'low'), 60)
