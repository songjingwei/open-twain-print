package main

import (
	_ "embed"
	"fmt"
	"log"
	"os"
	"time"

	"github.com/egoist/mygo"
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
	mygo.App.WhenReady(func() { start(args) })
	if err := mygo.App.Run(); err != nil {
		log.Fatal(err)
	}
}

func start(args Args) {
	win := openWindow(args.AgentURL)
	if installTray(win) {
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
}

func openWindow(agentURL string) *mygo.Window {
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
	return win
}

func showWindow(win *mygo.Window) {
	win.Show()
	win.Focus()
}

func installTray(win *mygo.Window) bool {
	tray, err := mygo.NewTray(mygo.TrayOptions{
		ID:      "office",
		Icon:    trayPNG,
		ToolTip: "OpenTwainPrint（关闭窗口会藏到托盘，后台任务继续）",
		Menu: mygo.NewMenu([]*mygo.MenuItem{
			{Label: "打开", Click: func(*mygo.MenuItem, *mygo.Window) { showWindow(win) }},
			{Label: "退出", Click: func(*mygo.MenuItem, *mygo.Window) {
				// Close the office UI only. The Agent keeps running jobs.
				mygo.App.Quit()
			}},
		}),
	})
	if err != nil {
		log.Println("tray:", err)
		return false
	}
	tray.OnClick(func() { showWindow(win) })
	return true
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
