package main

import (
	"strings"
	"testing"
)

func TestParseDefaultsURLWhenOmitted(t *testing.T) {
	got, err := parseArgs([]string{"--parent-pid", "42"})
	if err != nil {
		t.Fatal(err)
	}
	if got.AgentURL != "http://127.0.0.1:19876/" {
		t.Fatalf("url: %s", got.AgentURL)
	}
	if got.ParentPID != 42 {
		t.Fatalf("pid: %d", got.ParentPID)
	}
}

func TestParseEqualsFormAndIPv6Loopback(t *testing.T) {
	got, err := parseArgs([]string{"--agent-url=http://[::1]:54321/", "--parent-pid=9"})
	if err != nil {
		t.Fatal(err)
	}
	if !strings.Contains(got.AgentURL, ":54321/") {
		t.Fatalf("url: %s", got.AgentURL)
	}
	if !strings.Contains(got.AgentURL, "::1") {
		t.Fatalf("expected ::1 in %s", got.AgentURL)
	}
	if !strings.HasPrefix(got.AgentURL, "http://") {
		t.Fatalf("scheme: %s", got.AgentURL)
	}
	if got.ParentPID != 9 {
		t.Fatalf("pid: %d", got.ParentPID)
	}
}

func TestParseRejectsNonLoopback(t *testing.T) {
	reject := []string{
		"http://0.0.0.0:19876/",
		"http://192.168.1.8:19876/",
		"https://example.com/",
		"http://127.0.0.1:19876/api",
		"http://127.0.0.1:19876/?x=1",
	}
	for _, url := range reject {
		_, err := parseArgs([]string{"--agent-url", url, "--parent-pid", "1"})
		if err == nil || !strings.Contains(strings.ToLower(err.Error()), "loopback") {
			t.Fatalf("%s: want loopback error, got %v", url, err)
		}
	}
}

func TestParseParentPidOptional(t *testing.T) {
	got, err := parseArgs([]string{"--agent-url", "http://localhost:19876/"})
	if err != nil {
		t.Fatal(err)
	}
	if got.ParentPID != 0 {
		t.Fatalf("pid: %d", got.ParentPID)
	}
	if got.AgentURL != "http://localhost:19876/" {
		t.Fatalf("url: %s", got.AgentURL)
	}
}
