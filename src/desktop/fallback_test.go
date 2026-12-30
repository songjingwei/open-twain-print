package main

import (
	"strings"
	"testing"
)

func TestWebViewFallbackBodyIncludesLoopbackURL(t *testing.T) {
	body := webViewFallbackBody("http://127.0.0.1:19876/")
	for _, want := range []string{"http://127.0.0.1:19876/", "WebView", "Agent"} {
		if !strings.Contains(body, want) {
			t.Fatalf("missing %q in %s", want, body)
		}
	}
}

func TestWebViewFallbackBodyNormalizesSlash(t *testing.T) {
	body := webViewFallbackBody("  http://localhost:54321  ")
	if !strings.Contains(body, "http://localhost:54321/") {
		t.Fatalf("body: %s", body)
	}
}

func TestTrayToolTip(t *testing.T) {
	if !strings.Contains(trayToolTip(true), "托盘") {
		t.Fatal(trayToolTip(true))
	}
	if !strings.Contains(trayToolTip(false), "浏览器") {
		t.Fatal(trayToolTip(false))
	}
}
