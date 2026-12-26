---
name: chart-sales-data-from-the-web
description: "Chart sales data from the web in Excel, following a procedure recorded from a real session. Use when asked to chart sales data from the web, or to explain or document how to do it in Excel."
---

# Chart sales data from the web

> Built by steprec from a recording made 2026-12-25 15:21 (13 actions); not yet verified by replay. Check the inputs and the result before relying on it.

## Before you start

- Excel (`EXCEL.EXE` 16.0.20625.20254) is installed and open.
- The recording started in the window "Sales report.xlsx - Excel".

## Procedure

1. Select the **Data** tab.
   - Screenshot: [reference/screenshots/step01.jpeg](reference/screenshots/step01.jpeg)

2. Click the **From Web** button.
   - Screenshot: [reference/screenshots/step02.jpeg](reference/screenshots/step02.jpeg)

3. In the **URL** box, type `https://raw.githubusercontent.com/plotly/datasets/master/supermarket_Sales.csv`.
   - Screenshot: [reference/screenshots/step03.jpeg](reference/screenshots/step03.jpeg)

4. Click the **OK** button.
   - Screenshot: [reference/screenshots/step04.jpeg](reference/screenshots/step04.jpeg)

5. Click the **Load** button.
   - Screenshot: [reference/screenshots/step05.jpeg](reference/screenshots/step05.jpeg)

6. Select the **Insert** tab.
   - Screenshot: [reference/screenshots/step06.jpeg](reference/screenshots/step06.jpeg)

7. Click the **PivotTable** button.
   - Screenshot: [reference/screenshots/step07.jpeg](reference/screenshots/step07.jpeg)

8. Click the **OK** button.
   - Why: A thousand rows is too many to read. A PivotTable adds them up.
   - Screenshot: [reference/screenshots/step08.jpeg](reference/screenshots/step08.jpeg)

9. Select the **Product line** check box.
   - Screenshot: [reference/screenshots/step09.jpeg](reference/screenshots/step09.jpeg)

10. Select the **Total** check box.
   - Screenshot: [reference/screenshots/step10.jpeg](reference/screenshots/step10.jpeg)

11. Select the **Insert** tab.
   - Screenshot: [reference/screenshots/step11.jpeg](reference/screenshots/step11.jpeg)

12. Click the **Insert Column or Bar Chart** button.
   - Screenshot: [reference/screenshots/step12.jpeg](reference/screenshots/step12.jpeg)

13. Select **Clustered Column** in the **2-D Column** list.
   - Screenshot: [reference/screenshots/step13.jpeg](reference/screenshots/step13.jpeg)

## Run it

`procedure.json` is the recorded procedure. The step-recorder skill's `steprec.exe` can run it against the open application, finding each control by UI Automation and typing the inputs:

```powershell
steprec replay "<this skill's folder>"
steprec replay "<this skill's folder>" --dry-run     # only check every control can be found
```

Replay stops at the first control it cannot find and reports it as JSON. Then do the remaining steps by hand (or with computer use) from the procedure above.

## Finding the controls (UI Automation)

When driving the application yourself (UI Automation, pywinauto, FlaUI, or computer use), locate each target in the application window by AutomationId when it has one, otherwise by Name plus ControlType. Window titles include the document name, so match them by the application part. Keyboard steps send the keys listed; `"text"` is typed literally and `{input}` means the value of that input.

| Step | Action | Name | ControlType | AutomationId | ClassName | Window | Keys |
|---|---|---|---|---|---|---|---|
| 1 | click | Data | TabItem | TabData | NetUIRibbonTab | Sales report.xlsx - Excel |  |
| 2 | click | From Web | Button | GetPowerQueryDataFromWeb | NetUIRibbonButton | Sales report.xlsx - Excel |  |
| 3 | keys | URL | Edit |  |  | From Web | "https://raw.githubusercontent.com/plotly/datasets/master/supermarket_Sales.csv" |
| 4 | click | OK | Button |  |  | From Web |  |
| 5 | click | Load | Button |  |  | https://raw.githubusercontent.com/plotly/datasets/master/supermarket_Sales.csv |  |
| 6 | click | Insert | TabItem | TabInsert | NetUIRibbonTab | Sales report.xlsx - Excel |  |
| 7 | click | PivotTable | Button |  | NetUIRibbonButton | Sales report.xlsx - Excel |  |
| 8 | click | OK | Button |  | NetUIButton | PivotTable from table or range |  |
| 9 | click | Product line | CheckBox |  | NetUIFIELDLISTCHECKBOX | Sales report.xlsx - Excel |  |
| 10 | click | Total | CheckBox |  | NetUIFIELDLISTCHECKBOX | Sales report.xlsx - Excel |  |
| 11 | click | Insert | TabItem | TabInsert | NetUIRibbonTab | Sales report.xlsx - Excel |  |
| 12 | click | Insert Column or Bar Chart | MenuItem | ChartTypeColumnInsertGallery | NetUIAnchor | Sales report.xlsx - Excel |  |
| 13 | click | Clustered Column | ListItem |  | NetUIGalleryButton | Sales report.xlsx - Excel |  |

The full UI Automation ancestry of every target is in `procedure.json` (`uiaStack`).

## Check the result

- Compare the application with the final screenshot of the recording ([reference/screenshots/step13.jpeg](reference/screenshots/step13.jpeg)).
- Confirm the last action took effect: Select **Clustered Column** in the **2-D Column** list.

## Source

Recorded with steprec on 2026-12-25 (94 s). `reference/Guide.html` is the human-readable guide.
