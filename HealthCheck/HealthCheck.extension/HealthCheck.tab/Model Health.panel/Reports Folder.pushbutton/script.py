# -*- coding: utf-8 -*-
"""Opens the folder where health check reports are saved."""
__title__ = "Reports\nFolder"
__doc__ = "Open the folder containing previous health check dashboards."

import os
from pyrevit import script
from rvt_healthcheck import report

cfg = script.get_config("rvt_healthcheck")
try:
    d = cfg.get_option("output_dir", "") or report.default_output_dir()
except Exception:  # pyRevit 4.8 raises when the option was never saved
    d = report.default_output_dir()
if not os.path.isdir(d):
    os.makedirs(d)
os.startfile(d)
