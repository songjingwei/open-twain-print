package main

import (
	"fmt"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"testing"
)

// The signed DMG workflow passes the copied app's real resources to this test.
func TestInstalledMacAgent(t *testing.T) {
	resources := os.Getenv("OTP_TEST_MAC_RESOURCES")
	if resources == "" {
		t.Skip("requires a mounted macOS package")
	}
	root := t.TempDir()
	first, err := deployAgent(resources, root)
	if err != nil {
		t.Fatal(err)
	}
	if !agentComplete(first) {
		t.Fatal("missing agent files")
	}
	cached, err := deployAgent(t.TempDir(), root)
	if err != nil || cached != first {
		t.Fatalf("cached Agent: %s, %v", cached, err)
	}
}

func TestAgentBootstrapVersions(t *testing.T) {
	root := t.TempDir()
	for _, version := range []string{"0.1.9", "0.1.10", "1.0.0", ".stage-untrusted"} {
		dir := filepath.Join(root, version)
		if err := os.MkdirAll(filepath.Join(dir, "wwwroot"), 0700); err != nil {
			t.Fatal(err)
		}
		if err := os.WriteFile(filepath.Join(dir, macAgentName), nil, 0700); err != nil {
			t.Fatal(err)
		}
		if version != "1.0.0" {
			if err := os.WriteFile(filepath.Join(dir, "wwwroot/index.html"), nil, 0600); err != nil {
				t.Fatal(err)
			}
		}
	}
	for bundled, want := range map[string]string{"": "0.1.10", "0.1.1": "0.1.10", "0.2.0": "0.2.0"} {
		if actual, err := agentVersion(root, bundled); err != nil || actual != want {
			t.Fatalf("%q: %q %v", bundled, actual, err)
		}
	}
	if _, err := agentVersion(root, "../foo"); err == nil {
		t.Fatal("accepted an invalid version")
	}
}

func TestMacAgentReusesOnlyAgentEndpoint(t *testing.T) {
	for _, ok := range []bool{false, true} {
		server := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
			if ok && r.URL.Path == "/api/v1/version" {
				fmt.Fprint(w, `{"version":"0.1.1","platform":"osx-arm64","flavor":"full"}`)
			} else {
				fmt.Fprint(w, "unrelated service")
			}
		}))
		err := ensureAgent(t.TempDir(), t.TempDir(), server.URL+"/")
		server.Close()
		if (err == nil) != ok {
			t.Fatalf("valid=%t, err=%v", ok, err)
		}
	}
}
