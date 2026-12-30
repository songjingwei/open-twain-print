package main

import (
	"log"
	"strings"

	"github.com/egoist/mygo"
	s "github.com/egoist/mygo/style"
	"github.com/egoist/mygo/ui"
)

const webViewFallbackNotificationID = "webview-fallback"

func webViewFallbackBody(agentURL string) string {
	url := strings.TrimRight(strings.TrimSpace(agentURL), "/") + "/"
	return "无法创建桌面网页窗口（需要系统 WebView / Edge WebView2 Runtime）。Agent 仍在运行，请用浏览器打开 " + url
}

func openAgentInBrowser(agentURL string) {
	if err := mygo.Shell.OpenExternal(agentURL); err != nil {
		log.Println("open browser:", err)
	}
}

func notifyWebViewFallback(agentURL string) {
	n := mygo.NewNotification(mygo.NotificationOptions{
		ID:    webViewFallbackNotificationID,
		Title: "OpenTwainPrint",
		Body:  webViewFallbackBody(agentURL),
	})
	if err := n.Show(); err != nil {
		log.Println("notification:", err)
	}
}

func openFallbackWindow(agentURL string) *mygo.Window {
	win := mygo.NewWindow(mygo.WindowOptions{
		Title:           "OpenTwainPrint",
		Width:           520,
		Height:          360,
		MinWidth:        420,
		MinHeight:       280,
		StateKey:        "office-fallback",
		Hidden:          true,
		BackgroundColor: "#f5f5f7",
		Content:         ui.View(func() { fallbackView(agentURL) }),
	})
	win.SetIcon(trayPNG)
	win.OnReadyToShow(win.Show)
	return win
}

func fallbackView(agentURL string) {
	ui.Column().Style(s.Width(s.Fill), s.Height(s.Fill), s.Padding(28), s.Gap(12)).Children(func() {
		ui.Text("无法打开桌面网页窗口").Style(s.FontSize(20), s.FontWeight(s.Bold))
		ui.Text("需要系统 WebView（Windows 上为 Edge WebView2 Runtime）。Agent 仍在运行，扫描和打印不受影响。")
		ui.Text("请用浏览器打开办公界面：")
		ui.Text(agentURL).Style(s.FontWeight(s.Bold))
		ui.PrimaryButton("在浏览器中打开").OnClick(func() {
			go openAgentInBrowser(agentURL)
		})
	})
}
