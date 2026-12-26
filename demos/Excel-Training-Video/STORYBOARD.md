# Training video: record an Excel task with Step Recorder

**Viewer:** someone who has never used Step Recorder. **Goal:** they can record a task and share the guide.
Step Recorder is the subject; the Excel task is the example it records. Recordly films both.

## Data

`https://raw.githubusercontent.com/plotly/datasets/master/supermarket_Sales.csv`

Public practice data (plotly/datasets, MIT license): 1,000 supermarket sales, 17 columns. No key or sign-in.
Imported live with Excel's Data > From Web. Checked 2026-12-25: all 1,000 rows load.

| Product line | Sum of Total |
|---|---:|
| Food and beverages | 56,144.84 |
| Sports and travel | 55,122.83 |
| Electronic accessories | 54,337.53 |
| Fashion accessories | 54,305.89 |
| Home and lifestyle | 53,861.91 |
| Health and beauty | 49,193.74 |
| **Grand total** | **322,966.75** |

The file states no currency, so the narration doesn't either.

## Shots (words are in vo/narration.json)

| Chapter | Beats | On screen |
|---|---|---|
| Cover | intro, task | Step Recorder's window, then the blank workbook |
| 1 Start a recording | new, typed, toolbar | New recording; title "How to chart sales data from the web"; Record typed text; start; the toolbar |
| 2 Get the data | from-web, url, load, loaded | Data > From Web; type the URL (sped up in the edit); preview; Load; the table |
| 3 Summarize and chart | pivot, why, fields, chart, read | Insert > PivotTable > OK; Why note; tick Product line and Total; clustered column chart |
| 4 Share it | stop, guide, studio, training | Stop; the guide; the Studio; the training module |
| Recap | recap | Recap card and sign-off |

Why note typed on camera: "A thousand rows is too many to read. A PivotTable adds them up."

## Filming notes

- Several windows are on camera (Step Recorder, its toolbar, Excel, Excel's import window, the guide), so
  Recordly films the whole primary monitor, not one window. That monitor is 3440x1440: set it to a 16:9
  resolution for the take and restore it afterwards, or the film gets black bars.
- Input and safeguards come from `demos/Video/rig.py`: it stops if someone moves the mouse, and clicks only
  allowed windows (add Excel). Its backdrop hides the desktop.
- Use demo settings with their own library, so real recordings are never on camera or changed.
- The tray copy of Step Recorder must be closed first and reopened afterwards.
- Keep the Office account name and photo out of shot, and out of the guide's screenshots.
- Excel may show an "Access Web content" window on a PC that hasn't used this address. Check in rehearsal.
