import FloorboardCore
import SwiftUI
import UIKit

/// Shows one of: setup, "connecting", "not answering", the panel.
final class RootViewController: UIViewController {
    private enum Screen { case none, setup, connecting, unreachable, panel }
    private var screen = Screen.none
    private var current: UIViewController?
    private var connecting: Task<Void, Never>?
    /// The panel stays alive under the setup screen, so Cancel returns to it as it was.
    private var panel: PanelViewController?

    override func viewDidLoad() {
        super.viewDidLoad()
        view.backgroundColor = .page
    }

    func start(setup: Bool) {
        if let host = Settings.host, !setup { connect(host) } else { openSetup() }
    }

    /// Back in the foreground: a host that did not answer may do so now.
    func becameActive() {
        if screen == .unreachable, let host = Settings.host { connect(host) }
    }

    func openSetup() {
        guard screen != .setup else { return }
        connecting?.cancel()
        let cancel: (() -> Void)? = panel.map { p in { [weak self] in self?.show(p, .panel) } }
        let model = SetupModel(connected: { [weak self] in self?.open($0) }, cancel: cancel)
        show(UIHostingController(rootView: SetupView(model: model)), .setup)
    }

    private func connect(_ host: String) {
        connecting?.cancel()
        show(UIHostingController(rootView: ConnectingView(
            host: HostAddress.display(host),
            change: { [weak self] in self?.openSetup() })), .connecting)
        connecting = Task { [weak self] in
            // the first attempt can fail just because Wi-Fi is still coming up
            var problem = await Network.problem(host)
            if problem != nil, !Task.isCancelled {
                try? await Task.sleep(for: .seconds(1))
                problem = await Network.problem(host)
            }
            guard !Task.isCancelled, let self else { return }
            if let problem { self.unreachable(problem) } else { self.open(host) }
        }
    }

    private func unreachable(_ problem: String) {
        panel = nil
        show(UIHostingController(rootView: UnreachableView(
            host: HostAddress.display(Settings.host ?? ""), problem: problem,
            retry: { [weak self] in if let h = Settings.host { self?.connect(h) } },
            change: { [weak self] in self?.openSetup() })), .unreachable)
    }

    private func open(_ host: String) {
        Settings.host = host
        let p = PanelViewController(origin: host)
        p.onSetup = { [weak self] in self?.openSetup() }
        p.onFailure = { [weak self, weak p] in if let self, self.panel === p { self.unreachable($0) } }
        panel = p
        show(p, .panel)
    }

    private func show(_ next: UIViewController, _ kind: Screen) {
        let old = current
        current = next
        screen = kind
        addChild(next)
        next.view.frame = view.bounds
        next.view.autoresizingMask = [.flexibleWidth, .flexibleHeight]
        view.addSubview(next.view)
        next.didMove(toParent: self)
        if let old, old !== next {
            old.willMove(toParent: nil)
            old.view.removeFromSuperview()
            old.removeFromParent()
        }
        UIApplication.shared.isIdleTimerDisabled = kind == .panel && Settings.keepAwake
    }
}
