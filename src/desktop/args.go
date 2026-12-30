package main

import (
	"fmt"
	"net"
	"net/url"
	"strconv"
	"strings"
)

const defaultAgentURL = "http://127.0.0.1:19876/"

// Args is the Agent launch contract: --agent-url and optional --parent-pid.
// Missing URL defaults to http://127.0.0.1:19876/. Non-loopback hosts are rejected.
type Args struct {
	AgentURL  string
	ParentPID int
}

func parseArgs(argv []string) (Args, error) {
	var rawURL *string
	var pid *int
	for i := 0; i < len(argv); i++ {
		token := argv[i]
		switch {
		case token == "--agent-url" || token == "-agent-url":
			if i+1 >= len(argv) {
				return Args{}, fmt.Errorf("Desktop requires --agent-url <http loopback origin>")
			}
			i++
			v := argv[i]
			rawURL = &v
		case strings.HasPrefix(strings.ToLower(token), "--agent-url="):
			v := token[len("--agent-url="):]
			rawURL = &v
		case token == "--parent-pid" || token == "-parent-pid":
			if i+1 >= len(argv) {
				return Args{}, fmt.Errorf("Desktop requires --parent-pid <agent pid>")
			}
			n, err := strconv.Atoi(argv[i+1])
			if err != nil || n <= 0 {
				return Args{}, fmt.Errorf("Desktop requires --parent-pid <agent pid>")
			}
			pid = &n
			i++
		case strings.HasPrefix(strings.ToLower(token), "--parent-pid="):
			raw := token[len("--parent-pid="):]
			n, err := strconv.Atoi(raw)
			if err != nil || n <= 0 {
				return Args{}, fmt.Errorf("Desktop requires --parent-pid <agent pid>")
			}
			pid = &n
		}
	}
	src := defaultAgentURL
	if rawURL != nil {
		src = *rawURL
	}
	origin, err := requireLoopbackOrigin(src)
	if err != nil {
		return Args{}, err
	}
	out := Args{AgentURL: origin}
	if pid != nil {
		out.ParentPID = *pid
	}
	return out, nil
}

func requireLoopbackOrigin(raw string) (string, error) {
	raw = strings.TrimSpace(raw)
	if raw == "" {
		return "", fmt.Errorf("Desktop requires --agent-url <http loopback origin>")
	}
	u, err := url.Parse(raw)
	if err != nil || !u.IsAbs() {
		return "", fmt.Errorf("Desktop requires --agent-url <http loopback origin>")
	}
	if u.Scheme != "http" && u.Scheme != "https" {
		return "", fmt.Errorf("Only HTTP(S) loopback Agent origins are allowed")
	}
	if u.Port() == "" {
		return "", fmt.Errorf("Only HTTP(S) loopback Agent origins are allowed")
	}
	host := strings.Trim(u.Hostname(), "[]")
	if host != "127.0.0.1" && !strings.EqualFold(host, "localhost") && host != "::1" {
		return "", fmt.Errorf("Only HTTP(S) loopback Agent origins are allowed")
	}
	if u.RawQuery != "" || u.Fragment != "" {
		return "", fmt.Errorf("Only HTTP(S) loopback Agent origins are allowed")
	}
	path := strings.TrimRight(u.EscapedPath(), "/")
	if path != "" && path != "/" {
		return "", fmt.Errorf("Only HTTP(S) loopback Agent origins are allowed")
	}
	hostPort := u.Host
	if host == "::1" {
		hostPort = net.JoinHostPort("::1", u.Port())
	}
	return u.Scheme + "://" + hostPort + "/", nil
}
