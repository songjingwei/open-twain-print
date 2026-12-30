// Run after packaging, before uploading an artifact. Use only the standard library.
package main

import (
	"archive/zip"
	"fmt"
	"os"
	"path/filepath"
	"strings"
)

func must(err error) {
	if err != nil {
		panic(err)
	}
}

func verify(name, rid string, headless bool) {
	z, err := zip.OpenReader(name)
	must(err)
	defer z.Close()
	files := map[string]bool{}
	for _, entry := range z.File {
		path := strings.TrimPrefix(strings.ReplaceAll(entry.Name, `\`, "/"), "OpenTwainPrint/")
		if headless && strings.HasPrefix(path, "desktop/") {
			panic(name + " contains desktop files")
		}
		files[path] = entry.UncompressedSize64 > 0
	}
	agent, desktop := "OpenTwainPrint.Agent", "desktop/opentwainprint-desktop"
	switch rid {
	case "win-x64":
		agent += ".exe"
		desktop = "desktop/OpenTwainPrint.Desktop.exe"
	case "osx-arm64":
		desktop = "desktop/OpenTwainPrint.Desktop.app/Contents/MacOS/OpenTwainPrint.Desktop"
	}
	needed := []string{agent, "wwwroot/index.html", "LICENSE", "NOTICE", "THIRD-PARTY-NOTICES.md"}
	if !headless {
		needed = append(needed, desktop)
	}
	for _, path := range needed {
		if !files[path] {
			panic(name + " missing " + path)
		}
	}
}

func main() {
	rid := os.Args[1]
	suffixes := map[string][]string{
		"win-x64": {".zip", "-setup.exe"}, "osx-arm64": {".zip", ".dmg"},
		"linux-x64": {".zip", ".deb", ".rpm", ".tar.gz"}, "linux-arm64": {".zip", ".deb", ".rpm", ".tar.gz"},
	}[rid]
	if len(suffixes) == 0 {
		panic("unknown platform")
	}
	must(os.Chdir("artifacts"))
	must(os.Mkdir("verified", 0755))
	for _, flavor := range []string{"", "-headless"} {
		base := "OpenTwainPrint-" + rid + flavor
		verify(base+".zip", rid, flavor != "")
		for _, suffix := range suffixes {
			name := base + suffix
			info, err := os.Stat(name)
			must(err)
			if !info.Mode().IsRegular() || info.Size() == 0 {
				panic(name)
			}
			must(os.Link(name, filepath.Join("verified", name)))
			fmt.Println(name, info.Size())
		}
	}
}
