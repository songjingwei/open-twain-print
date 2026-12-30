package main

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"net/http"
	"os"
	"os/exec"
	"path/filepath"
	"strings"
	"time"

	"golang.org/x/mod/semver"
)

const macAgentName = "OpenTwainPrint.Agent"

// An independently upgraded desktop may not contain the bootstrap archive.
// Keep the newest complete Agent, including one installed by a later DMG.
func agentVersion(root, bundled string) (string, error) {
	if bundled != "" && (!semver.IsValid("v"+bundled) || strings.ContainsAny(bundled, "/\\")) {
		return "", errors.New("安装包版本无效")
	}
	best := bundled
	entries, err := os.ReadDir(root)
	if err != nil && !os.IsNotExist(err) {
		return "", err
	}
	for _, e := range entries {
		v := e.Name()
		if !e.IsDir() || !semver.IsValid("v"+v) || semver.Compare("v"+v, "v"+best) <= 0 {
			continue
		}
		if agentComplete(filepath.Join(root, v)) {
			best = v
		}
	}
	if best == "" {
		return "", errors.New("没有找到本机服务，请从完整 DMG 重新安装应用")
	}
	return best, nil
}

func agentComplete(dir string) bool {
	for _, name := range []string{macAgentName, "wwwroot/index.html"} {
		info, err := os.Stat(filepath.Join(dir, name))
		if err != nil || !info.Mode().IsRegular() {
			return false
		}
	}
	return true
}

func deployAgent(resources, root string) (string, error) {
	data, err := os.ReadFile(filepath.Join(resources, "agent-version"))
	if err != nil && !os.IsNotExist(err) {
		return "", err
	}
	version, err := agentVersion(root, strings.TrimSpace(string(data)))
	if err != nil {
		return "", err
	}
	dir := filepath.Join(root, version)
	if agentComplete(dir) {
		return dir, nil
	}
	if err = os.MkdirAll(root, 0700); err != nil {
		return "", err
	}
	temp, err := os.MkdirTemp(root, ".install-")
	if err != nil {
		return "", err
	}
	defer os.RemoveAll(temp)
	if err = exec.Command("/usr/bin/ditto", "-x", "-k", filepath.Join(resources, "agent.zip"), temp).Run(); err != nil {
		return "", fmt.Errorf("无法解压本机服务: %w", err)
	}
	stage := filepath.Join(temp, "OpenTwainPrint")
	if !agentComplete(stage) {
		return "", errors.New("安装包缺少本机服务或办公页面")
	}
	if err = os.Rename(stage, dir); err != nil && !agentComplete(dir) {
		return "", err
	}
	return dir, nil
}

func agentReady(client *http.Client, origin string) (bool, error) {
	resp, err := client.Get(origin + "api/v1/version")
	if err != nil {
		return false, nil
	}
	defer resp.Body.Close()
	var info struct{ Version, Platform, Flavor string }
	if resp.StatusCode != 200 || json.NewDecoder(io.LimitReader(resp.Body, 4096)).Decode(&info) != nil || info.Platform != "osx-arm64" || info.Version == "" || (info.Flavor != "full" && info.Flavor != "headless") {
		return false, errors.New("本机端口已被其他程序占用，请检查 19876 端口")
	}
	return true, nil
}

func ensureAgent(resources, root, origin string) error {
	client := &http.Client{Timeout: time.Second, Transport: &http.Transport{}, CheckRedirect: func(*http.Request, []*http.Request) error { return http.ErrUseLastResponse }}
	defer client.CloseIdleConnections()
	if ready, err := agentReady(client, origin); ready || err != nil {
		return err
	}
	dir, err := deployAgent(resources, root)
	if err != nil {
		return err
	}
	cmd := exec.Command(filepath.Join(dir, macAgentName))
	cmd.Dir = dir
	cmd.Env = append(os.Environ(), "OTP_HEADLESS=1", "OTP_MANAGED_MAC=1")
	if err = cmd.Start(); err != nil {
		return err
	}
	done := make(chan error, 1)
	go func() { done <- cmd.Wait() }()
	ctx, cancel := context.WithTimeout(context.Background(), 30*time.Second)
	defer cancel()
	for {
		if ready, err := agentReady(client, origin); ready || err != nil {
			return err
		}
		select {
		case <-done:
			return errors.New("本机服务启动失败，请检查端口或重新安装应用")
		case <-ctx.Done():
			return errors.New("等待本机服务启动超时，请稍后重新打开应用")
		case <-time.After(250 * time.Millisecond):
		}
	}
}
