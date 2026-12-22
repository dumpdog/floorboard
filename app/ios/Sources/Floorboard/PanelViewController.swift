import FloorboardCore
import UIKit
import WebKit

/// The host's panel in a web view, with the system's own tab bar and toolbar over it (docs/NATIVE-BRIDGE.md).
///
/// The bars are a real `UITabBarController` and `UINavigationController` without content: UIKit draws them, gives them the glass, and puts them in the
/// side strip on an iPhone Duo. What they cover reaches the panel as ordinary safe area; where the fold is, as a message.
final class PanelViewController: UIViewController {
    var onSetup: () -> Void = {}
    var onFailure: (String) -> Void = { _ in }

    private let origin: String
    private let content = WebViewController()
    private var web: WKWebView { content.web }
    private let tabs = UITabBarController()
    private let page = UIViewController()
    private lazy var toolbar = UINavigationController(rootViewController: page)
    private let tabOverlay = BarOverlay(), toolbarOverlay = BarOverlay()

    private var tabItems: [PanelMessage.Tab] = []
    private var actions: [PanelMessage.ToolbarItem] = []
    private var pageTitle = ""
    private var titleInStrip: Bool?
    /// Until the first page has loaded.
    private let loading = UIActivityIndicatorView(style: .medium)
    /// The panel asked for bars. Pages that do not (/admin, an older host) get the whole screen.
    private var hasBars = false
    private var modal = false
    private var fold: Fold?

    /// `contentLayoutGuide` (iOS 26) is how the footprint of the bar is known. On an iPad UIKit puts the tab bar at the top, where the toolbar already is:
    /// there, and before iOS 26, the panel draws its own navigation.
    static var nativeBars: Bool {
        if #available(iOS 26.0, *) { return UIDevice.current.userInterfaceIdiom == .phone }
        return false
    }

    init(origin: String) {
        self.origin = origin
        super.init(nibName: nil, bundle: nil)
    }
    required init?(coder: NSCoder) { fatalError("not used") }

    override func viewDidLoad() {
        super.viewDidLoad()
        view.backgroundColor = .page
        embed(content, in: view)
        loading.translatesAutoresizingMaskIntoConstraints = false
        loading.accessibilityLabel = "Loading the panel"
        view.addSubview(loading)
        NSLayoutConstraint.activate([
            loading.centerXAnchor.constraint(equalTo: view.centerXAnchor),
            loading.centerYAnchor.constraint(equalTo: view.centerYAnchor),
        ])
        loading.startAnimating()
        web.navigationDelegate = self
        web.uiDelegate = self
        web.configuration.userContentController.add(WeakHandler(self), name: Bridge.handler)

        page.view.backgroundColor = .clear
        toolbar.view.backgroundColor = .clear
        tabs.view.backgroundColor = .clear
        tabs.delegate = self
        let bars: [(BarOverlay, UIViewController)] = [(toolbarOverlay, toolbar), (tabOverlay, tabs)]
        for (overlay, controller) in bars {
            overlay.frame = view.bounds
            overlay.autoresizingMask = [.flexibleWidth, .flexibleHeight]
            overlay.isHidden = true
            view.addSubview(overlay)
            embed(controller, in: overlay)
            overlay.bars = controller.view
        }
        toolbarOverlay.emptyBar = toolbar.navigationBar

        if #available(iOS 27.1, *) {
            // Bending does not always change the window's size, so layout alone would miss it. The angle itself is not used.
            view.addInteraction(UIHingeInteraction { [weak self] _, _ in self?.updateFold() })
        }
        updateScript()
        if let url = URL(string: origin + "/") { web.load(URLRequest(url: url)) }
    }

    private func embed(_ child: UIViewController, in container: UIView) {
        addChild(child)
        child.view.frame = container.bounds
        child.view.autoresizingMask = [.flexibleWidth, .flexibleHeight]
        container.addSubview(child.view)
        child.didMove(toParent: self)
    }

    // MARK: Layout

    override func viewDidLayoutSubviews() {
        super.viewDidLayoutSubviews()
        updateInsets()
        updateFold()
    }

    override func viewSafeAreaInsetsDidChange() {
        super.viewSafeAreaInsetsDidChange()
        settle()
    }

    override func viewWillTransition(to size: CGSize, with coordinator: UIViewControllerTransitionCoordinator) {
        super.viewWillTransition(to: size, with: coordinator)
        coordinator.animate(alongsideTransition: nil) { [weak self] _ in self?.settle() }
    }

    /// UIKit finishes placing the bars a little after the first layout pass, so look again.
    private func settle() {
        for delay in [0, 0.35] {
            DispatchQueue.main.asyncAfter(deadline: .now() + delay) { [weak self] in
                guard let self else { return }
                self.updateToolbar()
                self.updateInsets()
                self.updateFold()
            }
        }
    }

    /// What the bars cover beyond the system's safe area, each edge on its own: on an iPhone Duo only one side has the strip.
    private func updateInsets() {
        guard hasBars, #available(iOS 26.0, *) else { return content.setExtra(.zero) }
        let system = view.safeAreaInsets, size = view.bounds
        var extra = UIEdgeInsets.zero
        let free = [
            tabs.view.convert(tabs.contentLayoutGuide.layoutFrame, to: view),
            page.view.convert(page.view.safeAreaLayoutGuide.layoutFrame, to: view),
        ]
        for f in free where f.width > 0 && f.height > 0 {
            extra.top = max(extra.top, f.minY - system.top)
            extra.left = max(extra.left, f.minX - system.left)
            extra.bottom = max(extra.bottom, size.maxY - f.maxY - system.bottom)
            extra.right = max(extra.right, size.maxX - f.maxX - system.right)
        }
        content.setExtra(extra)
    }

    /// The fold in the web view's coordinates. It is reported while the display is flat too, then with `active` false.
    private func updateFold(resend: Bool = false) {
        var now: Fold?
        if #available(iOS 27.1, *) {
            let regions = web.reservedRegions(kind: .division, options: .includeInactive)
            if let r = regions.first(where: \.isActive) ?? regions.first {
                now = Fold(x: r.frame.minX, y: r.frame.minY, w: r.frame.width, h: r.frame.height, active: r.isActive)
            }
        }
        if now != fold {
            fold = now
            updateScript()
        } else if !resend { return }
        content.run(Bridge.layout(now))
    }

    /// A page load (also a reload by the panel itself) must start with the present layout.
    private func updateScript() {
        let c = web.configuration.userContentController
        c.removeAllUserScripts()
        c.addUserScript(WKUserScript(
            source: Bridge.bootstrap(version: AppInfo.version, debug: AppInfo.debug, nativeBars: Self.nativeBars, fold: fold),
            injectionTime: .atDocumentStart, forMainFrameOnly: true))
    }

    // MARK: Bars

    fileprivate func receive(_ message: PanelMessage) {
        switch message {
        case let .tabs(items, selected):
            guard Self.nativeBars else { return }
            hasBars = true
            show(items, selected: selected)
        case let .toolbar(title, items):
            pageTitle = title
            actions = items
            updateToolbar(force: true)
        case let .modal(open):
            modal = open
        case let .theme(dark):
            Settings.dark = dark
            view.window?.overrideUserInterfaceStyle = dark ? .dark : .light
        case .openSetup:
            return onSetup()
        }
        showBars()
    }

    private func showBars() {
        for overlay in [toolbarOverlay, tabOverlay] {
            overlay.isHidden = !hasBars
            // Hidden under a popup, but still taking their room: the page behind must not jump.
            let alpha: CGFloat = modal ? 0 : 1
            if overlay.alpha != alpha { UIView.animate(withDuration: UIAccessibility.isReduceMotionEnabled ? 0 : 0.2) { overlay.alpha = alpha } }
            overlay.accessibilityElementsHidden = modal
        }
        view.setNeedsLayout()
        settle()
    }

    private func hideBars() {
        hasBars = false
        modal = false
        showBars()
    }

    private func show(_ items: [PanelMessage.Tab], selected: String?) {
        if items.map(\.id) != tabItems.map(\.id) {
            tabs.setViewControllers(items.map { _ in
                let c = UIViewController()
                c.view.backgroundColor = .clear
                return c
            }, animated: false)
        }
        if items != tabItems {
            for (c, t) in zip(tabs.viewControllers ?? [], items) {
                c.tabBarItem.title = t.title
                c.tabBarItem.image = UIImage(systemName: Symbols.tab(t))
                c.tabBarItem.badgeValue = t.badge == .triggered ? "!" : nil
                // the alarm state is otherwise only a change of symbol
                let state: String? = switch t.badge {
                case .armed: "armed"
                case .changing: "arming or disarming"
                case .triggered: "alarm triggered"
                case nil: nil
                }
                c.tabBarItem.accessibilityLabel = state.map { "\(t.title), \($0)" } ?? t.title
            }
            tabItems = items
        }
        if let i = items.firstIndex(where: { $0.id == selected }), tabs.selectedIndex != i { tabs.selectedIndex = i }
    }

    /// The title stands between the buttons in a horizontal bar; the vertical strip has no room for one.
    private func updateToolbar(force: Bool = false) {
        var strip = false
        if #available(iOS 27.1, *) { strip = traitCollection.verticalBarEdge != .unspecified }
        guard force || strip != titleInStrip else { return }
        titleInStrip = strip
        page.navigationItem.title = strip ? nil : pageTitle
        let buttons = actions.enumerated().map { index, item in
            let b = UIBarButtonItem(image: UIImage(systemName: Symbols.name(id: item.id, icon: item.icon)), style: .plain, target: self, action: #selector(toolbarTapped(_:)))
            b.tag = index
            b.title = item.title
            // the "!" on Status means the host cannot be reached
            b.accessibilityLabel = item.id == "status" && item.badge ? "\(item.title), host unreachable" : item.title
            b.isSelected = item.on
            if #available(iOS 26.0, *), item.badge { b.badge = .string("!") }
            return b
        }
        // runs from the trailing edge inwards, and from the bottom up in the strip
        page.navigationItem.rightBarButtonItems = buttons.reversed()
    }

    @objc private func toolbarTapped(_ sender: UIBarButtonItem) {
        guard actions.indices.contains(sender.tag) else { return }
        content.run(Bridge.toolbar(actions[sender.tag].id))
    }
}

extension PanelViewController: UITabBarControllerDelegate {
    func tabBarController(_ controller: UITabBarController, shouldSelect viewController: UIViewController) -> Bool {
        if let i = controller.viewControllers?.firstIndex(of: viewController), tabItems.indices.contains(i) { content.run(Bridge.select(tabItems[i].id)) }
        return true
    }
}

// MARK: Web view

extension PanelViewController: WKNavigationDelegate, WKUIDelegate {
    func webView(_ webView: WKWebView, decidePolicyFor action: WKNavigationAction) async -> WKNavigationActionPolicy {
        // frames of the page are the host's business; the page itself stays on the chosen host
        if let frame = action.targetFrame, !frame.isMainFrame { return .allow }
        if action.targetFrame != nil, HostAddress.sameOrigin(action.request.url, origin) { return .allow }
        if action.targetFrame == nil { return .allow }   // a new window: decided in createWebViewWith
        openOutside(action)
        return .cancel
    }

    /// target=_blank: pages of the host open here, others in Safari.
    func webView(_ webView: WKWebView, createWebViewWith configuration: WKWebViewConfiguration, for action: WKNavigationAction, windowFeatures: WKWindowFeatures) -> WKWebView? {
        if HostAddress.sameOrigin(action.request.url, origin) { webView.load(action.request) } else { openOutside(action) }
        return nil
    }

    private func openOutside(_ action: WKNavigationAction) {
        guard action.navigationType == .linkActivated, let url = action.request.url, ["http", "https"].contains(url.scheme?.lowercased() ?? "") else { return }
        UIApplication.shared.open(url)
    }

    func webView(_ webView: WKWebView, decidePolicyFor response: WKNavigationResponse) async -> WKNavigationResponsePolicy {
        if response.isForMainFrame, let status = (response.response as? HTTPURLResponse)?.statusCode, status >= 500 {
            onFailure("The host answered with an error (\(status)).")
            return .cancel
        }
        return .allow
    }

    func webView(_ webView: WKWebView, didCommit navigation: WKNavigation!) {
        hideBars()   // they come back when the new page asks for them
        // pages without bars (/admin) need a way back
        webView.allowsBackForwardNavigationGestures = webView.url?.path().hasPrefix("/admin") == true
    }

    func webView(_ webView: WKWebView, didFinish navigation: WKNavigation!) {
        loading.stopAnimating()
        updateFold(resend: true)
    }

    func webView(_ webView: WKWebView, didFailProvisionalNavigation navigation: WKNavigation!, withError error: any Error) { failed(error) }

    /// The connection was lost after the page had started to arrive.
    func webView(_ webView: WKWebView, didFail navigation: WKNavigation!, withError error: any Error) { failed(error) }

    private func failed(_ error: any Error) {
        loading.stopAnimating()
        let e = error as NSError
        if e.code == NSURLErrorCancelled || e.domain == "WebKitErrorDomain" { return }
        onFailure(e.localizedDescription)
    }

    func webViewWebContentProcessDidTerminate(_ webView: WKWebView) { webView.reload() }

    // The admin page asks before it restarts the host or deletes something.
    func webView(_ webView: WKWebView, runJavaScriptAlertPanelWithMessage message: String, initiatedByFrame frame: WKFrameInfo) async {
        _ = await ask(message, cancel: false)
    }
    func webView(_ webView: WKWebView, runJavaScriptConfirmPanelWithMessage message: String, initiatedByFrame frame: WKFrameInfo) async -> Bool {
        await ask(message, cancel: true)
    }
    private func ask(_ message: String, cancel: Bool) async -> Bool {
        guard view.window != nil, presentedViewController == nil else { return false }
        return await withCheckedContinuation { done in
            let a = UIAlertController(title: nil, message: message, preferredStyle: .alert)
            if cancel { a.addAction(UIAlertAction(title: "Cancel", style: .cancel) { _ in done.resume(returning: false) }) }
            a.addAction(UIAlertAction(title: "OK", style: .default) { _ in done.resume(returning: true) })
            present(a, animated: true)
        }
    }
}

/// `WKUserContentController` keeps its handlers alive; this one does not keep the panel.
private final class WeakHandler: NSObject, WKScriptMessageHandler {
    private weak var panel: PanelViewController?
    init(_ panel: PanelViewController) { self.panel = panel }

    func userContentController(_ controller: WKUserContentController, didReceive message: WKScriptMessage) {
        guard message.frameInfo.isMainFrame, let m = PanelMessage(message.body) else { return }
        panel?.receive(m)
    }
}

/// Holds the web view in a controller of its own, because only a controller can add to the safe area.
private final class WebViewController: UIViewController {
    let web: WKWebView = {
        let c = WKWebViewConfiguration()
        c.allowsInlineMediaPlayback = true
        c.mediaTypesRequiringUserActionForPlayback = []
        let w = WKWebView(frame: .zero, configuration: c)
        w.isInspectable = AppInfo.debug
        w.isOpaque = false
        w.backgroundColor = .page
        w.scrollView.backgroundColor = .page
        w.scrollView.contentInsetAdjustmentBehavior = .never
        w.scrollView.bounces = false
        return w
    }()

    override func loadView() { view = web }

    func setExtra(_ insets: UIEdgeInsets) {
        let i = UIEdgeInsets(top: max(0, insets.top), left: max(0, insets.left), bottom: max(0, insets.bottom), right: max(0, insets.right))
        if i != additionalSafeAreaInsets { additionalSafeAreaInsets = i }
    }

    func run(_ script: String) { web.evaluateJavaScript(script) }
}

/// Lets touches through to the panel everywhere except on the bar itself.
private final class BarOverlay: UIView {
    weak var bars: UIView?
    /// A bar that fills its row: touches next to its buttons belong to the panel.
    weak var emptyBar: UIView?

    override func hitTest(_ point: CGPoint, with event: UIEvent?) -> UIView? {
        guard !isHidden, alpha > 0.5, let bars, let hit = bars.hitTest(convert(point, to: bars), with: event), hit !== bars, hit !== emptyBar else { return nil }
        // UIKit draws the tab items in a container of its own, not inside `UITabBar`, so rule out the content area instead of looking for the bar.
        var v: UIView? = hit
        while let c = v, c !== bars {
            if String(describing: type(of: c)).contains("TransitionView") { return nil }
            v = c.superview
        }
        return hit
    }
}
