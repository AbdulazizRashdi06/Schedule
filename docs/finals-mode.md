# Finals Mode for Classy

After teaching ends, students see all their own final exams on Home. They can swipe down to see exam weeks. The student menu opens the full university schedule separately.

## Agreed scope

- An admin can switch Finals Mode on. Regular classes give way to personal finals on Home.
- Admins can upload multiple PDFs per semester, review and correct the extracted exams, publish them and replace each schedule independently.
- Start with the supplied Winter 2026 bachelor finals. Apply the confirmed correction from 2 AM to **2 PM** to all 37 noon exams in this file.

## Winter Semester 2026

The four-page bachelor PDF lists 95 exams and 121 distinct course codes on eight dates from 31 December 2026 to 12 January 2027. It includes examiners but no rooms or section numbers. There are 32 morning, 37 noon and 26 afternoon exams. Page 3 lists “CS4 CS4” as the examiner for AI 4 106. Review flags that entry and keeps the original text unless staff edit it.

## Private source document

The server checks the exact Winter 2026 file by SHA-256. The source stays out of Git, public assets and the Docker image. The deployed API reads it from the persistent volume at `/app/data/finals/Winter2026.pdf` on startup. Supply a readable file for the app user and restart the app after replacing it. If the file is missing or different, staff can still upload PDFs. The prepared review option stays hidden.

For local builds and private tests, place the original at `server/UniSchedule.Api/Finals/Winter2026.pdf` before building. Git ignores that path. Local builds copy it to the test and app output directories. The two tests that inspect the exact original require that file.

## Publish and activate

Owners and RSA staff use **Admin → Finals**. Finals Mode starts off. The prepared schedule is available for review before publication.

1. Select **Fall 2026** in the semester picker. Classy calls the teaching term Fall and the university labels the exam period Winter.
2. Select **Review Winter 2026**. Use **Open source PDF** to compare the rows with the original table. Only this exact file receives the confirmed 2 PM correction.
3. Select **Review changes**. Correct any marked rows. Check the unmatched codes against the semester’s course list. An unmatched code can appear in **All finals** but cannot put an exam on a student's Home until it matches a selected course. Review again after making edits.
4. Select **Publish schedule**. Repeat for any additional PDFs. Check the course coverage shown on the Finals page.
5. On the current semester, select **Activate Finals Mode** and confirm. Students see the change when their timetable next loads or refreshes.

### Updating schedules

- **Upload PDF** adds an independent schedule. Use a selectable-text table with Course Code, Course Name, Date, Start and End columns. The reader also recognises optional examiner and room columns. Supply Oman times. Use a maximum of 5 MB, 40 pages and 1,000 exams per PDF. Scanned images need a text export first.
- **Review & edit** changes published rows. **Replace PDF** replaces just that schedule. The existing version stays in place until publication. **View individual changes** compares the published and draft rows. When another staff member has changed the data, review the latest schedules before starting over.
- Drafts live in the open review screen. Leaving it discards unpublished changes. The server stores the published exam rows. The original Winter 2026 PDF stays in private storage for staff review. Other uploads are processed without retaining the PDF.
- **Turn off Finals Mode** restores classes and keeps published exams. **Withdraw** removes one schedule and turns the mode off if it was the last. Publishing a different semester also restores classes.
- Finals are separate from the [class importer](../server/UniSchedule.Api/Schedule/ScheduleImport.cs) and [Semester Planner](./semester-planner.md#access-and-first-use). Switching modes leaves course selections, teacher views, calendar feeds and notification preferences unchanged.

## Student views

- **Home** lists all personal exams by date, highlights the next one and keeps completed exams visible. Tap any exam for details. A missing room appears as “To be announced”.
- Exams match selected course codes across sections. Spaces and case are ignored, and hyphens are preserved. Matching multiple codes on a shared exam shows it once. With no matches, Home offers a link to check course selections.
- Swipe down or tap **Exam weeks**. Weeks start on Sunday and use the actual exam times. Move between weeks with horizontal swipes, the arrow buttons or the keyboard. Snap mode uses buttons. Tap **My finals** to return.
- **Menu → All finals** opens the searchable university schedule. Filter by schedule when several are published. Offline access uses the signed-in student's saved personal timetable. The university list needs a connection.

## Verification

1. Check all 95 rows, the December to January transition and the corrected durations. Retain shared codes even where text wraps across lines.
2. Check both 31 December Calculus sittings. CS 1 145 starts at 9 AM. ENG 1 145 and AGEO 1 145 start at 3 PM. A title match alone could assign the wrong time.
3. Check that BE 1 101, IBSM 1 101 and LOG 1 101 each find the same Business Mathematics 1 exam, once per student.
4. Publish two schedules, revise one, test a stale review and switch the mode off and on. Confirm classes, picks and the other schedule survive.
5. Verify permissions, personal and university lists, empty results, week gestures, keyboard controls and account changes in an isolated test environment.
