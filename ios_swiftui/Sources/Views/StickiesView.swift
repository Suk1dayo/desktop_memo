import SwiftUI

struct StickiesView: View {
    @EnvironmentObject private var store: AppStore

    @State private var editingNote: StickyNote?
    @State private var showingNewNote: Bool = false

    private let columns = [
        GridItem(.adaptive(minimum: 165), spacing: 12)
    ]

    var body: some View {
        NavigationStack {
            ScrollView {
                if store.data.StickyNotes.isEmpty {
                    ContentUnavailableView {
                        Label("暂无便签", systemImage: "note.text")
                    } actions: {
                        Button("新建便签") { showingNewNote = true }
                            .buttonStyle(.borderedProminent)
                    }
                    .frame(maxWidth: .infinity, minHeight: 360)
                    .padding(.top, 24)
                } else {
                    LazyVGrid(columns: columns, spacing: 12) {
                        ForEach(store.data.StickyNotes) { note in
                            StickyCardView(note: note) {
                                editingNote = note
                            }
                            .transition(.scale(scale: 0.92).combined(with: .opacity))
                            .contextMenu {
                                Button {
                                    editingNote = note
                                } label: {
                                    Label("编辑", systemImage: "pencil")
                                }
                                Button(role: .destructive) {
                                    _Concurrency.Task {
                                        await store.deleteNote(id: note.Id)
                                    }
                                } label: {
                                    Label("删除", systemImage: "trash")
                                }
                            }
                        }
                    }
                    .animation(.spring(response: 0.34, dampingFraction: 0.72), value: store.data.StickyNotes)
                    .padding(16)
                }
            }
            .background(Theme.canvas)
            .refreshable {
                await store.pullRemote()
            }
            .navigationTitle("便签")
            .toolbar {
                ToolbarItem(placement: .topBarTrailing) {
                    Button {
                        showingNewNote = true
                    } label: {
                        Image(systemName: "plus")
                    }
                    .accessibilityLabel("新建便签")
                }
            }
            .sheet(isPresented: $showingNewNote) {
                StickyEditorSheet(note: nil)
            }
            .sheet(item: $editingNote) { note in
                StickyEditorSheet(note: note)
            }
        }
    }
}

private struct StickyCardView: View {
    @EnvironmentObject private var store: AppStore
    let note: StickyNote
    let onEdit: () -> Void

    @State private var dayOffset: Int = 0
    @State private var quickTitle: String = ""

    private var filteredTasks: [MemoTask] {
        switch note.FilterMode {
        case "all":
            return store.data.Tasks.filter { !$0.Completed }
        case "q1":
            return store.data.Tasks.filter { !$0.Completed && $0.Quadrant == 1 }
        case "q2":
            return store.data.Tasks.filter { !$0.Completed && $0.Quadrant == 2 }
        case "q3":
            return store.data.Tasks.filter { !$0.Completed && $0.Quadrant == 3 }
        case "q4":
            return store.data.Tasks.filter { !$0.Completed && $0.Quadrant == 4 }
        default:
            return store.data.Tasks.filter { $0.NoteId == note.Id }
        }
    }

    private var targetDate: Date {
        Calendar(identifier: .gregorian).date(byAdding: .day, value: dayOffset, to: Date()) ?? Date()
    }

    private var dayCourses: [CourseItem] {
        let week = store.data.Timetable.computeCurrentWeek(now: targetDate)
        let dow = DateHelper.isoWeekday(for: targetDate)
        return store.data.Timetable.courses(forWeek: week, dayOfWeek: dow)
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(spacing: 6) {
                Text(note.Title.isEmpty ? "桌面便签" : note.Title)
                    .font(.headline)
                    .foregroundStyle(Theme.ink)
                    .lineLimit(1)
                Spacer(minLength: 4)
                Button {
                    onEdit()
                } label: {
                    Image(systemName: "slider.horizontal.3")
                        .font(.caption.weight(.semibold))
                        .foregroundStyle(Theme.secondaryInk)
                }
                .buttonStyle(.plain)
            }

            Text(note.filterLabel)
                .font(.caption2.weight(.semibold))
                .padding(.horizontal, 8)
                .padding(.vertical, 3)
                .background(Theme.accent.opacity(0.12))
                .foregroundStyle(Theme.accent)
                .clipShape(Capsule())

            let trimmedContent = note.Content.trimmingCharacters(in: .whitespacesAndNewlines)
            if !trimmedContent.isEmpty {
                Text(note.Content)
                    .font(.subheadline)
                    .foregroundStyle(Theme.ink)
                    .lineLimit(5)
                    .multilineTextAlignment(.leading)
            }

            if note.FilterMode == "timetable" {
                timetableSection
            } else {
                tasksSection
            }
        }
        .frame(maxWidth: .infinity, minHeight: 150, alignment: .topLeading)
        .warmCard(padding: 14, cornerRadius: 16)
    }

    @ViewBuilder
    private var timetableSection: some View {
        let week = store.data.Timetable.computeCurrentWeek(now: targetDate)
        let dow = DateHelper.isoWeekday(for: targetDate)
        HStack {
            Text("第\(week)周 · \(DateHelper.weekdayName(dow))")
                .font(.caption.weight(.semibold))
                .foregroundStyle(Theme.secondaryInk)
            Spacer()
            HStack(spacing: 4) {
                daySwitchChip("今", offset: 0)
                daySwitchChip("明", offset: 1)
            }
        }

        if store.data.Timetable.Courses.isEmpty {
            Text("暂无排课")
                .font(.caption)
                .foregroundStyle(Theme.secondaryInk)
        } else if dayCourses.isEmpty {
            Text(dayOffset == 0 ? "今日无课" : "明日无课")
                .font(.caption)
                .foregroundStyle(Theme.secondaryInk)
        } else {
            VStack(alignment: .leading, spacing: 6) {
                ForEach(dayCourses.prefix(5)) { course in
                    HStack(spacing: 6) {
                        RoundedRectangle(cornerRadius: 2)
                            .fill(Color(hex: course.ColorHex))
                            .frame(width: 3, height: 22)
                        VStack(alignment: .leading, spacing: 1) {
                            Text(course.Name)
                                .font(.caption.weight(.semibold))
                                .foregroundStyle(Theme.ink)
                                .lineLimit(1)
                            let st = course.effectiveStartTime(using: store.data.Timetable.SectionTimes)
                            let et = course.effectiveEndTime(using: store.data.Timetable.SectionTimes)
                            Text(course.Location.isEmpty ? "\(st)-\(et)" : "\(st)-\(et) · \(course.Location)")
                                .font(.caption2)
                                .foregroundStyle(Theme.secondaryInk)
                                .lineLimit(1)
                        }
                    }
                }
            }
        }
    }

    private func daySwitchChip(_ title: String, offset: Int) -> some View {
        Button {
            withAnimation(.spring(response: 0.3, dampingFraction: 0.72)) {
                dayOffset = offset
            }
        } label: {
            Text(title)
                .font(.caption2.weight(.semibold))
                .padding(.horizontal, 7)
                .padding(.vertical, 3)
                .background(dayOffset == offset ? Theme.accent : Theme.subtle)
                .foregroundStyle(dayOffset == offset ? Color.white : Theme.secondaryInk)
                .clipShape(Capsule())
        }
        .buttonStyle(.plain)
    }

    @ViewBuilder
    private var tasksSection: some View {
        let items = filteredTasks
        if !items.isEmpty {
            VStack(alignment: .leading, spacing: 6) {
                ForEach(items.prefix(6)) { task in
                    HStack(alignment: .top, spacing: 6) {
                        Button {
                            _Concurrency.Task {
                                await store.toggleTaskComplete(id: task.Id)
                            }
                        } label: {
                            Image(systemName: task.Completed ? "checkmark.circle.fill" : "circle")
                                .font(.subheadline)
                                .foregroundStyle(task.Completed ? Theme.success : Theme.secondaryInk)
                        }
                        .buttonStyle(.plain)

                        Text(task.Title)
                            .font(.caption)
                            .foregroundStyle(task.Completed ? Theme.secondaryInk : Theme.ink)
                            .strikethrough(task.Completed)
                            .lineLimit(2)
                    }
                }
            }
        }

        Spacer(minLength: 0)

        HStack(spacing: 6) {
            TextField("快速添加待办", text: $quickTitle)
                .font(.caption)
                .padding(.horizontal, 8)
                .padding(.vertical, 6)
                .background(Theme.subtle)
                .clipShape(RoundedRectangle(cornerRadius: 8, style: .continuous))
                .onSubmit { submitQuickTask() }

            Button {
                submitQuickTask()
            } label: {
                Image(systemName: "plus.circle.fill")
                    .font(.body)
                    .foregroundStyle(Theme.accent)
            }
            .buttonStyle(.plain)
            .disabled(quickTitle.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
        }
    }

    private func submitQuickTask() {
        let clean = quickTitle.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !clean.isEmpty else { return }
        let q: Int
        switch note.FilterMode {
        case "q1": q = 1
        case "q2": q = 2
        case "q3": q = 3
        case "q4": q = 4
        default: q = 0
        }
        let draft = MemoTask(
            Title: clean,
            Quadrant: q,
            NoteId: note.FilterMode == "custom" ? note.Id : ""
        )
        quickTitle = ""
        _Concurrency.Task {
            await store.upsertTask(draft)
        }
    }
}

struct StickyEditorSheet: View {
    @EnvironmentObject private var store: AppStore
    @Environment(\.dismiss) private var dismiss

    let note: StickyNote?

    @State private var title: String = ""
    @State private var content: String = ""
    @State private var filterMode: String = "custom"
    @State private var showScratchpad: Bool = true

    var body: some View {
        NavigationStack {
            Form {
                Section("便签标题与类型") {
                    TextField("标题", text: $title)
                    Picker("展示模式", selection: $filterMode) {
                        Text("独立便签（自由文本）").tag("custom")
                        Text("全部日程").tag("all")
                        Text("今日课表").tag("timetable")
                        Text("Q1 重要且紧急").tag("q1")
                        Text("Q2 重要不紧急").tag("q2")
                        Text("Q3 紧急不重要").tag("q3")
                        Text("Q4 不重要不紧急").tag("q4")
                    }
                    Toggle("显示随手记正文区", isOn: $showScratchpad)
                }

                Section("正文内容") {
                    TextEditor(text: $content)
                        .frame(minHeight: 200)
                }

                if let note {
                    Section {
                        Button("删除此便签", role: .destructive) {
                            _Concurrency.Task {
                                await store.deleteNote(id: note.Id)
                                dismiss()
                            }
                        }
                    }
                }
            }
            .scrollContentBackground(.hidden)
            .background(Theme.canvas)
            .navigationTitle(note == nil ? "新建便签" : "编辑便签")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("取消") { dismiss() }
                }
                ToolbarItem(placement: .confirmationAction) {
                    Button("保存") {
                        var draft = note ?? StickyNote()
                        let cleanTitle = title.trimmingCharacters(in: .whitespacesAndNewlines)
                        draft.Title = cleanTitle.isEmpty ? "桌面便签" : cleanTitle
                        draft.Content = content
                        draft.FilterMode = filterMode
                        draft.ShowScratchpad = showScratchpad
                        _Concurrency.Task {
                            await store.upsertNote(draft)
                            dismiss()
                        }
                    }
                }
            }
            .onAppear {
                if let note {
                    title = note.Title
                    content = note.Content
                    filterMode = note.FilterMode
                    showScratchpad = note.ShowScratchpad
                }
            }
        }
    }
}
