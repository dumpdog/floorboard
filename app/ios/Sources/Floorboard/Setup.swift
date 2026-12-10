import FloorboardCore
import SwiftUI

@MainActor @Observable final class SetupModel {
    var address: String
    var subnet = ""
    var found: [String] = []
    var searching = false
    var searchNote: String?
    var checking = false
    var problem: String?
    var keepAwake = Settings.keepAwake { didSet { Settings.keepAwake = keepAwake } }

    let cancel: (() -> Void)?
    private let connected: (String) -> Void
    private var search: Task<Void, Never>?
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
        search = Task { [weak self] in
            for await host in Discovery.probe(all, check: { await Network.problem($0, timeout: 1.2) == nil }) { self?.found.append(host) }
            guard let self, !Task.isCancelled else { return }
            self.searching = false
            if self.found.isEmpty { self.searchNote = "No host found. Floorboard needs Local Network access (Settings, Apps, Floorboard). Search again, or enter the address." }
        }
    }

    /// iOS asks for Local Network access during the first search, which therefore finds nothing. Search again once the question is answered.
    func phase(_ p: ScenePhase) {
        if p != .active { interrupted = interrupted || searching } else if interrupted, found.isEmpty { find() }
    }

    func connect(_ input: String) {
        guard !checking else { return }
        problem = nil
        switch HostAddress.normalise(input) {
        case let .failure(e): problem = e.message
        case let .success(origin):
            checking = true
            Task {
                let p = await Network.problem(origin)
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
                    ToolbarItem(placement: .cancellationAction) { Button("Cancel", systemImage: "xmark", action: cancel) }
                }
            }
        }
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
                Button { model.connect(host) } label: {
                    Label {
                        VStack(alignment: .leading) {
                            Text("Floorboard host")
                            Text(HostAddress.display(host)).font(.footnote).foregroundStyle(.secondary)
                        }
                    } icon: { Image(systemName: "server.rack") }
                }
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
            if let p = model.problem { Text(p).foregroundStyle(.red) } else { Text("A bare address uses http on port 8095. Plain http works on your own network only.") }
        }
    }
}

struct ConnectingView: View {
    let host: String
    var body: some View {
        OffTheFold {
            VStack(spacing: 16) {
                ProgressView()
                Text("Connecting to \(host)").foregroundStyle(.secondary)
            }
        }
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
                Button("Retry", action: retry).buttonStyle(.borderedProminent)
                Button("Change server", action: change)
            }
        }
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
