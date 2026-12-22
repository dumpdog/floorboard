import FloorboardCore
import SwiftUI
import UIKit

@MainActor @Observable final class SetupModel {
    var address: String
    var subnet = ""
    var found: [String] = []
    var searching = false
    var searchNote: String?
    var checking = false
    var problem: String? {
        didSet {
            // a section footer changing is silent to VoiceOver
            if let problem { UIAccessibility.post(notification: .announcement, argument: problem) }
        }
    }
    /// The found host whose button was tapped, so that its error shows there. Nil for the address field.
    var tapped: String?
    var keepAwake = Settings.keepAwake { didSet { Settings.keepAwake = keepAwake } }

    let cancel: (() -> Void)?
    private let connected: (String) -> Void
    private var search: Task<Void, Never>?
    private var check: Task<Void, Never>?
    private var checked = 0
    private var interrupted = false

    init(connected: @escaping (String) -> Void, cancel: (() -> Void)?) {
        self.connected = connected
        self.cancel = cancel
        let saved = Settings.host ?? ""
        address = saved.hasPrefix("https://") ? saved : HostAddress.display(saved)
    }

    func find() {
        var networks = Network.interfaces()
        if !subnet.trimmingCharacters(in: .whitespaces).isEmpty {
            guard let s = Discovery.parseSubnet(subnet) else { searchNote = "Use a subnet like 10.20.30.0/24."; return }
            networks = [s]
        }
        let all = Discovery.candidates(networks)
        guard !all.isEmpty else { searchNote = "No private network found. Join your Wi-Fi, or enter the address instead."; return }
        search?.cancel()
        found = []
        searchNote = nil
        searching = true
        interrupted = false
        checked = 0
        search = Task { [weak self] in
            let hosts = Discovery.probe(all, progress: { [weak self] n in await self?.progress(n) }, check: { await Network.problem($0, timeout: 1.2) == nil })
            for await host in hosts { self?.found.append(host) }
            guard let self, !Task.isCancelled else { return }
            self.searching = false
            self.searchNote = Discovery.sweepNote(found: self.found.count, checked: self.checked, total: all.count)
        }
    }

    private func progress(_ n: Int) { checked = n }

    /// The user is leaving: a late answer must not switch host.
    func abandon() {
        check?.cancel()
        search?.cancel()
        checking = false
        searching = false
    }

    /// iOS asks for Local Network access during the first search, which therefore finds nothing. Search again once the question is answered.
    func phase(_ p: ScenePhase) {
        if p != .active { interrupted = interrupted || searching } else if interrupted, found.isEmpty { find() }
    }

    func connect(_ input: String, found host: String? = nil) {
        guard !checking else { return }
        problem = nil
        tapped = host
        switch HostAddress.normalise(input) {
        case let .failure(e): problem = e.message
        case let .success(origin):
            checking = true
            check = Task {
                let p = await Network.problem(origin)
                guard !Task.isCancelled else { return }
                checking = false
                if let p { problem = p } else { search?.cancel(); connected(origin) }
            }
        }
    }
}

struct SetupView: View {
    @State var model: SetupModel
    @Environment(\.scenePhase) private var phase

    var body: some View {
        NavigationStack {
            Form {
                find
                address
                Section {
                    Toggle("Keep the screen on", isOn: $model.keepAwake)
                } footer: {
                    Text("For a phone that stands on a table or hangs on a wall.\n\n\(AppInfo.name) \(AppInfo.version). The panel itself comes from your host.")
                }
            }
            .navigationTitle("Floorboard")
            .toolbar {
                if let cancel = model.cancel {
                    ToolbarItem(placement: .cancellationAction) { Button("Cancel", systemImage: "xmark") { model.abandon(); cancel() } }
                }
            }
        }
        .tint(Color(uiColor: .accent))
        .onChange(of: phase) { _, p in model.phase(p) }
    }

    private var find: some View {
        Section {
            Button { model.find() } label: {
                HStack {
                    Label("Search", systemImage: "magnifyingglass")
                    Spacer()
                    if model.searching { ProgressView() }
                }
            }
            .disabled(model.searching)
            ForEach(model.found, id: \.self) { host in
                Button { model.connect(host, found: host) } label: {
                    Label {
                        VStack(alignment: .leading) {
                            Text("Floorboard host")
                            Text(HostAddress.display(host)).font(.footnote).foregroundStyle(.secondary)
                            if model.tapped == host, let p = model.problem { Text(p).font(.footnote).foregroundStyle(.red) }
                        }
                    } icon: { Image(systemName: "server.rack") }
                }
                .disabled(model.checking)
            }
            TextField("Other subnet, e.g. 10.20.30.0/24", text: $model.subnet)
                .keyboardType(.numbersAndPunctuation)
                .autocorrectionDisabled()
                .onSubmit { model.find() }
        } header: {
            Text("Find on this network")
        } footer: {
            if let n = model.searchNote { Text(n) }
        }
    }

    private var address: some View {
        Section {
            TextField("10.0.0.5 or https://panel.example.com", text: $model.address)
                .keyboardType(.URL)
                .textInputAutocapitalization(.never)
                .autocorrectionDisabled()
                .submitLabel(.go)
                .onSubmit { model.connect(model.address) }
                .accessibilityLabel("Host address")
            Button { model.connect(model.address) } label: {
                HStack {
                    Text("Connect")
                    Spacer()
                    if model.checking { ProgressView() }
                }
            }
            .disabled(model.checking)
        } header: {
            Text("Enter an address")
        } footer: {
            if let p = model.problem, model.tapped == nil { Text(p).foregroundStyle(.red) } else { Text("A bare address uses http on port 8095. Plain http works on your own network only.") }
        }
    }
}

struct ConnectingView: View {
    let host: String
    let change: () -> Void
    var body: some View {
        OffTheFold {
            VStack(spacing: 16) {
                ProgressView()
                Text("Connecting to \(host)").foregroundStyle(.secondary)
                Button("Change server", action: change)
            }
        }
        .tint(Color(uiColor: .accent))
    }
}

struct UnreachableView: View {
    let host: String
    let problem: String
    let retry: () -> Void
    let change: () -> Void

    var body: some View {
        OffTheFold {
            ContentUnavailableView {
                Label("The host is not answering", systemImage: "wifi.exclamationmark")
            } description: {
                Text("\(host)\n\(problem)")
            } actions: {
                Button(action: retry) { Text("Retry").foregroundStyle(Color(uiColor: .onAccent)) }.buttonStyle(.borderedProminent)
                Button("Change server", action: change)
            }
        }
        .tint(Color(uiColor: .accent))
    }
}

/// Centres its content in the larger part of a bent display instead of on the fold.
private struct OffTheFold<Content: View>: View {
    @ViewBuilder let content: Content

    var body: some View {
        GeometryReader { proxy in
            content
                .frame(maxWidth: .infinity, maxHeight: .infinity)
                .padding(clear(proxy))
        }
    }

    private func clear(_ proxy: GeometryProxy) -> EdgeInsets {
        var e = EdgeInsets()
        let size = proxy.size
        guard #available(iOS 27.1, *), let f = proxy.reservedRegions(kind: .division).first(where: { $0.isActive })?.frame else { return e }
        if f.height > f.width {
            if f.minX > size.width - f.maxX { e.trailing = size.width - f.minX } else { e.leading = f.maxX }
        } else if f.minY > size.height - f.maxY { e.bottom = size.height - f.minY } else { e.top = f.maxY }
        return e
    }
}
