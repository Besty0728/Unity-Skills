# YooAsset Quick Start

Each step is one `POST /skill/<name>?expectProject=<project>` call. Replace `<port>` and `<project>`.

## 0. Probe the installation

```
curl -s "http://localhost:<port>/skill/yooasset?expectProject=<project>" -d '{"action":"check_installed"}'
```

Works even when the package is missing. The response includes `installed`, `packageVersion`, `apiLine` (`"2.x"`, `"3.x"` or null), `supportedRange` and `versionSupported`.

## 1. Configure collectors

```
curl -s "http://localhost:<port>/skill/yooasset_collector?expectProject=<project>" -d '{"action":"rules","ruleKind":"all"}'
curl -s "http://localhost:<port>/skill/yooasset_collector?expectProject=<project>" -d '{"action":"create_package","packageName":"DefaultPackage"}'
curl -s "http://localhost:<port>/skill/yooasset_collector?expectProject=<project>" -d '{"action":"create_group","packageName":"DefaultPackage","groupName":"UI","activeRule":"EnableGroup","assetTags":"ui"}'
curl -s "http://localhost:<port>/skill/yooasset_collector?expectProject=<project>" -d '{"action":"add_collector","packageName":"DefaultPackage","groupName":"UI","collectPath":"Assets/GameRes/UI","collectorType":"MainAssetCollector","addressRule":"AddressByFileName","packRule":"PackDirectory","filterRule":"CollectAll"}'
curl -s "http://localhost:<port>/skill/yooasset_collector?expectProject=<project>" -d '{"action":"configure_package","packageName":"DefaultPackage","enableAddressable":true,"supportExtensionless":true,"locationToLower":false}'
curl -s "http://localhost:<port>/skill/yooasset_collector?expectProject=<project>" -d '{"action":"save","fixErrors":true}'
```

## 2. Simulate build

Fast, with no file I/O:

```
curl -s "http://localhost:<port>/skill/yooasset?expectProject=<project>" -d '{"action":"simulate_build","packageName":"DefaultPackage"}'
```

## 3. Real build

```
curl -s "http://localhost:<port>/skill/yooasset?expectProject=<project>" -d '{"action":"build","packageName":"DefaultPackage","packageVersion":"1.0.0","pipeline":"ScriptableBuildPipeline","compression":"LZ4","fileNameStyle":"HashName","verifyBuildingResult":true}'
```

The response includes `outputDirectory`. The report is `<outputDirectory>/<PackageName>_<PackageVersion>.report`; see [build-and-reports](build-and-reports.md).

## 4. Analyze the report

```
curl -s "http://localhost:<port>/skill/yooasset_report?expectProject=<project>" -d '{"action":"bundles","reportPath":"<report>","sortBy":"size","limit":20}'
curl -s "http://localhost:<port>/skill/yooasset_report?expectProject=<project>" -d '{"action":"independent_assets","reportPath":"<report>"}'
```

## 5. Optional PlayMode validation

This enters Play Mode and runs asynchronously. Poll the job, then clean up.

```
curl -s "http://localhost:<port>/skill/yooasset?expectProject=<project>" -d '{"action":"validate_runtime","packageName":"DefaultPackage","assetLocation":"ui/example","restoreEditMode":true,"cleanup":true}'
curl -s "http://localhost:<port>/skill/yooasset?expectProject=<project>" -d '{"action":"validation_result","jobId":"<jobId>"}'
```
