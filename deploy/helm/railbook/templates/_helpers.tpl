{{/* Common labels. Disjoint from railbook.selector so both can be applied together. */}}
{{- define "railbook.labels" -}}
app.kubernetes.io/part-of: railbook
app.kubernetes.io/managed-by: {{ .Release.Service }}
helm.sh/chart: {{ .Chart.Name }}-{{ .Chart.Version | replace "+" "_" }}
railbook.io/environment: {{ .Values.global.environment }}
{{- end -}}

{{- define "railbook.selector" -}}
app.kubernetes.io/name: {{ . }}
app.kubernetes.io/component: workload
{{- end -}}

{{/* <registry>/<image or service name>:<tag> for a (name, service) pair. */}}
{{- define "railbook.image" -}}
{{- $g := .root.Values.global.image -}}
{{- printf "%s/%s:%s" $g.registry (.svc.image | default .name) (.svc.tag | default $g.tag) -}}
{{- end -}}

{{/* Environment shared by the Deployment and its migration Job. */}}
{{- define "railbook.env" -}}
{{- $root := .root -}}
{{- if ne .svc.dotnet false }}
- name: ASPNETCORE_ENVIRONMENT
  value: {{ $root.Values.global.aspnetEnvironment | quote }}
- name: OTEL_SERVICE_NAME
  value: {{ .name | quote }}
{{- range $k, $v := $root.Values.dotnetEnv }}
{{- if $v }}
- name: {{ $k }}
  value: {{ $v | quote }}
{{- end }}
{{- end }}
{{- end }}
{{- range $k, $v := .svc.env }}
- name: {{ $k }}
  value: {{ $v | quote }}
{{- end }}
{{- range $k, $key := .svc.secretEnv }}
- name: {{ $k }}
  valueFrom:
    secretKeyRef:
      name: {{ $root.Values.secrets.name }}
      key: {{ $key }}
{{- end }}
{{- end -}}
