package main

import (
	_ "embed"
	"fmt"
	"log"
	"os"
	"path/filepath"
	"runtime"
	"time"

	"github.com/egoist/mygo"
	"github.com/egoist/mygo/plugins/updater"
)

//go:embed resources/tray.png
var trayPNG []byte

func main() {
	args, err := parseArgs(os.Args[1:])
	if err != nil {
		fmt.Fprintln(os.Stderr, err)
		os.Exit(2)
	}

	mygo.App.SetName("OpenTwainPrint")
	mygo.Use(updater.New(updater.Options{Language: "zh-Hans", OfferRelaunch: true}))
	mygo.App.OnNotificationClick(func(id string) {
		if id == webViewFallbackNotificationID {
			go openAgentInBrowser(args.AgentURL)
		}
	})
	if runtime.GOOS == "darwin" && args.ParentPID == 0 && args.AgentURL == defaultAgentURL {
		if !mygo.App.RequestSingleInstanceLock() {
			return
		}
		var window *mygo.Window
		show := func() {
			if window != nil {
				showWindow(window)
			}
		}
		mygo.App.OnSecondInstance(func([]string, string) { show() })
		mygo.App.OnActivate(func(visible bool) {
			if !visible {
				show()
			}
		})
		mygo.App.WhenReady(func() {
			go func() {
				resources, err := mygo.App.Path(mygo.PathResources)
				if err == nil {
					var data string
					data, err = mygo.App.Path(mygo.PathUserData)
					if err == nil {
						err = ensureAgent(resources, filepath.Join(data, "agent"), args.AgentURL)
					}
				}
				if err != nil {
					_, _ = mygo.Dialog.Message(mygo.MessageOptions{Title: "OpenTwainPrint", Message: "无法启动扫描打印服务", Detail: err.Error()})
					mygo.RunOnMain(mygo.App.Quit)
					return
				}
				mygo.RunOnMain(func() { window = start(args) })
			}()
		})
	} else {
		mygo.App.WhenReady(func() { start(args) })
	}
	if err := mygo.App.Run(); err != nil {
		log.Fatal(err)
	}
}

func start(args Args) *mygo.Window {
	win, webview := openOfficeWindow(args.AgentURL)
	if !webview {
		notifyWebViewFallback(args.AgentURL)
	}
	if installTray(win, args.AgentURL, webview, args.ParentPID == 0) {
		win.OnClose(func(e *mygo.CloseEvent) {
			if !e.Quitting {
				e.PreventDefault()
				win.Hide()
			}
		})
	} else {
		win.OnClosed(func() { mygo.App.Quit() })
	}
	watchParent(args.ParentPID)
	return win
}

func openOfficeWindow(agentURL string) (win *mygo.Window, webview bool) {
	if !mygo.WebViewAvailable() {
		log.Println("system webview unavailable; showing browser fallback")
		return openFallbackWindow(agentURL), false
	}
	defer func() {
		if r := recover(); r != nil {
			log.Printf("webview window failed: %v; showing browser fallback", r)
			win = openFallbackWindow(agentURL)
			webview = false
		}
	}()
	return openWebViewWindow(agentURL), true
}

func openWebViewWindow(agentURL string) *mygo.Window {
	win := mygo.NewWindow(mygo.WindowOptions{
		Title:           "OpenTwainPrint",
		URL:             agentURL,
		Width:           1180,
		Height:          780,
		MinWidth:        880,
		MinHeight:       560,
		StateKey:        "office",
		Hidden:          true,
		BackgroundColor: "#f5f5f7",
	})
	win.SetIcon(trayPNG)
	win.OnReadyToShow(win.Show)
	if page := win.Page(); page != nil {
		page.OnDidFailLoad(func(err *mygo.LoadError) {
			log.Printf("webview load failed: %v", err)
			notifyWebViewFallback(agentURL)
		})
	}
	return win
}

func showWindow(win *mygo.Window) {
	win.Show()
	win.Focus()
}

func installTray(win *mygo.Window, agentURL string, webview, standalone bool) bool {
	openLabel := "打开"
	if !webview {
		openLabel = "打开说明"
	}
	items := []*mygo.MenuItem{
		{Label: openLabel, Click: func(*mygo.MenuItem, *mygo.Window) { showWindow(win) }},
		{Label: "在浏览器中打开", Click: func(*mygo.MenuItem, *mygo.Window) {
			go openAgentInBrowser(agentURL)
		}},
		{Label: "检查桌面客户端更新… (" + mygo.App.Version() + ")", Click: func(*mygo.MenuItem, *mygo.Window) {
			updater.CheckForUpdates()
		}},
	}
	if runtime.GOOS == "darwin" && standalone {
		items = append(items, &mygo.MenuItem{Label: "登录时打开", Type: mygo.MenuItemCheckbox, Checked: mygo.App.OpenAtLogin(), Click: func(item *mygo.MenuItem, _ *mygo.Window) {
			if err := mygo.App.SetOpenAtLogin(item.IsChecked()); err != nil {
				item.SetChecked(mygo.App.OpenAtLogin())
				log.Println(err)
			}
		}})
	}
	items = append(items, &mygo.MenuItem{Label: "退出", Click: func(*mygo.MenuItem, *mygo.Window) { mygo.App.Quit() }})
	tray, err := mygo.NewTray(mygo.TrayOptions{
		ID: "office", Icon: trayPNG, ToolTip: trayToolTip(webview), Menu: mygo.NewMenu(items),
	})
	if err != nil {
		log.Println("tray:", err)
		return false
	}
	tray.OnClick(func() { showWindow(win) })
	return true
}

func trayToolTip(webview bool) string {
	if webview {
		return "OpenTwainPrint（关闭窗口会藏到托盘，后台任务继续）"
	}
	return "OpenTwainPrint（桌面网页窗口不可用，请用浏览器打开环回控制台）"
}

func watchParent(pid int) {
	if pid <= 0 {
		return
	}
	go func() {
		for {
			if !processAlive(pid) {
				mygo.RunOnMain(func() { mygo.App.Quit() })
				return
			}
			time.Sleep(2 * time.Second)
		}
	}()
}
