package io.github.lijiahua1024.dsreplica;

import java.util.ArrayList;
import java.util.List;
import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

/**
 * dist 分支上的 update.json，结构：
 * {"version":"0.10.4","size":5152591,"sha256":"<64 位 hex>","urls":["https://...","https://..."]}
 *
 * 之所以不用 GitHub API：api.github.com 在国内经常被污染或被限流（匿名 60 次/小时/IP），
 * 而 raw.githubusercontent.com 和几个代理镜像更稳，urls 里按顺序给出多个下载源。
 */
record UpdateManifest(String version, long size, String digest, List<String> urls) {
    static UpdateManifest parse(String json) throws JSONException {
        JSONObject object = new JSONObject(json);
        String version = object.getString("version");
        if (!version.matches("(0|[1-9][0-9]{0,8})(\\.(0|[1-9][0-9]{0,8})){2}")) {
            throw new JSONException("Invalid version");
        }
        long size = object.getLong("size");
        if (size <= 0 || size > 256L * 1024 * 1024) {
            throw new JSONException("Invalid size");
        }
        String digest = object.getString("sha256");
        if (!digest.matches("[0-9a-f]{64}")) {
            throw new JSONException("Invalid digest");
        }
        JSONArray array = object.getJSONArray("urls");
        List<String> urls = new ArrayList<>(array.length());
        for (int i = 0; i < array.length(); i++) {
            String url = array.getString(i);
            if (!url.startsWith("https://")) {
                throw new JSONException("Non-https URL");
            }
            urls.add(url);
        }
        if (urls.isEmpty()) {
            throw new JSONException("No download URLs");
        }
        return new UpdateManifest(version, size, digest, urls);
    }
}
