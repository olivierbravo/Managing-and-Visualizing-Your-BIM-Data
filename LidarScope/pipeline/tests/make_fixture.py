"""Écrit une petite tuile LTIL lue par le test C# (compatibilité Python → C#)."""
import os
import sys

import numpy as np

sys.path.insert(0, os.path.join(os.path.dirname(__file__), "..", ".."))
from pipeline import ltile  # noqa: E402

out = os.path.join(os.path.dirname(__file__), "..", "..", "dotnet", "LidarScope.Tests", "fixtures", "python_fixture.ltile")
os.makedirs(os.path.dirname(out), exist_ok=True)
v = np.array([[600.0, 600.5, 601.0, 601.5], [610.0, np.nan, 611.0, 611.5], [620.0, 620.5, 621.0, 1234.5]])
ltile.write(out, v, 925000.0, 6595000.0, 1.0)
print("→", os.path.normpath(out))
